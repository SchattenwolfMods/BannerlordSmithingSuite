using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;
using static SmithingSuite.Tests.TestStock;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// SPEC-SLICE7 at run level: the REST SMELT phase (C, AC7), charcoal-before-smelt execution
    /// and charcoal never below 0 across all phases (A, unit side of AC10), and the guard rules
    /// travelling through <see cref="SmithingRunOptions"/> (D).
    /// </summary>
    public class SmithingRunRestPassTests
    {
        private static SmithSnapshot Smith(string heroId, int stamina, int charcoalYield = 1)
            => new SmithSnapshot(heroId, heroId, stamina, maxStamina: 300, smeltEnergyCost: 10, refineEnergyCost: 6,
                refineFormulas: new[] { WoodToCharcoal(0, charcoalOut: charcoalYield), OreToIron1(1) });

        private static SmeltCandidate Stack(string stackKey, int count, int value = 10)
            => new SmeltCandidate(stackKey, stackKey, count, false, value, "tpl", false,
                stackKey, SmeltCandidate.VanillaCharcoalDelta, false, ItemQualityLevel.Common, false);

        private static SmithingRunOptions Options(int share, int maxSmeltValue = 0)
            => new SmithingRunOptions(share, new SmeltGuardRules(maxSmeltValue));

        [Fact]
        public void Execute_RestPassSmeltsWithLeftoverStamina_LimitedByCharcoal()
        {
            // SMELT share 20 % of 100 = 2 smelts. Refining has nothing to do (no ore, no consumer
            // for charcoal). The rest pass has 80 stamina (8 smelts) but only 3 charcoal left.
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 100) }, new[] { Stack("item-sword", 50) }, Of((Charcoal, 5)));

            var report = SmithingRun.Execute(connector, Options(20), new SmithingRunTests.NoOpTrace());

            var entry = Assert.Single(report.Entries);
            Assert.Equal(5, entry.Smelted);
            Assert.Equal(0, entry.Refined);
            Assert.Equal(0, connector.GetMaterialStock().Get(Charcoal));
            Assert.Equal(5, connector.ExecuteSmeltCallCount); // never asked the engine for a 6th
        }

        [Fact]
        public void Execute_RestPassIsSkipped_WhenNoSmithCanPayOneSmelt()
        {
            // 15 stamina, share 100: one smelt (10) leaves 5 < smelt cost.
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 15) }, new[] { Stack("item-sword", 50) }, Of((Charcoal, 50)));
            var trace = new RecordingTrace();

            var report = SmithingRun.Execute(connector, Options(100), trace);

            Assert.Equal(1, Assert.Single(report.Entries).Smelted);
            Assert.Equal(1, connector.ExecuteSmeltCallCount); // the rest pass planned nothing
            Assert.Contains("REST SMELT phase", trace.Sections);
            Assert.Contains(trace.Lines, line => line.StartsWith("Skipped"));
        }

        [Fact]
        public void Execute_WithNoWoodAndNoCharcoal_SmeltsNothing()
        {
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 100) }, new[] { Stack("item-sword", 50) }, Of());

            var report = SmithingRun.Execute(connector, Options(50), new SmithingRunTests.NoOpTrace());

            Assert.True(report.NothingHappened);
            Assert.Equal(0, connector.ExecuteSmeltCallCount);
            Assert.Equal(50, connector.RemainingOf("item-sword"));
        }

        [Fact]
        public void Execute_WithWoodButNoCharcoal_RefinesCharcoalBeforeSmelting_AndCharcoalNeverGoesNegative()
        {
            // Wood 4 = two CharcoalMaker refines = 6 charcoal: at most 6 smelts in the whole run.
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 200, charcoalYield: 3) }, new[] { Stack("item-sword", 50) }, Of((Wood, 4)));

            var report = SmithingRun.Execute(connector, Options(50), new SmithingRunTests.NoOpTrace());

            var entry = Assert.Single(report.Entries);
            Assert.Equal(6, entry.Smelted);
            Assert.Equal(2, entry.Refined); // charcoal refines count as refines
            Assert.StartsWith("refine:", connector.CallLog[0]);
            Assert.True(connector.LowestCharcoalSeen >= 0);
            Assert.Equal(0, connector.GetMaterialStock().Get(Charcoal));
            Assert.Equal(6, connector.ExecuteSmeltCallCount); // no smelt was refused for lack of charcoal
        }

        [Fact]
        public void Execute_WithShareZero_SmeltsNothingInAnyPhase_ButStillRefines()
        {
            // Share 0 means "smelting off": the rest pass must not smelt with what refining
            // leaves, although stamina (100 - 3 * 6), charcoal and candidates would all allow it.
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 100) }, new[] { Stack("item-sword", 5) }, Of((Charcoal, 50), (IronOre, 3)));
            var trace = new RecordingTrace();

            var report = SmithingRun.Execute(connector, Options(0), trace);

            var entry = Assert.Single(report.Entries);
            Assert.Equal(0, entry.Smelted);
            Assert.Equal(3, entry.Refined);
            Assert.Equal(0, connector.ExecuteSmeltCallCount);
            Assert.Equal(5, connector.RemainingOf("item-sword"));
            Assert.Contains(trace.Lines, line => line.StartsWith("Skipped: smelt stamina share is 0 %"));
        }

        [Fact]
        public void Execute_WithAShareAboveZero_StillRunsTheRestPass()
        {
            // Share 1 % of 100 = 1 stamina: the first SMELT phase cannot pay a single smelt, so
            // every smelt here comes from the rest pass (charcoal 3 is the limit).
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 100) }, new[] { Stack("item-sword", 50) }, Of((Charcoal, 3)));

            var report = SmithingRun.Execute(connector, Options(1), new SmithingRunTests.NoOpTrace());

            Assert.Equal(3, Assert.Single(report.Entries).Smelted);
            Assert.Equal(3, connector.ExecuteSmeltCallCount); // all three came from the rest pass
        }

        [Fact]
        public void Execute_CharcoalRefineFailsAtExecution_DependentSmeltsAreRefusedAndNotCounted_RetryReplans()
        {
            // SMELT phase (50 % of 100): plan = 1 charcoal refine (3 charcoal) + 3 smelts. The
            // refine fails in the engine, so live charcoal stays 0 and the connector's live guard
            // refuses all 3 smelts - none may be counted, and charcoal never goes negative. The
            // rest of the previewed plan still runs as shown; the refused work is then picked up
            // by the one bounded retry, which plans from the REAL state.
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 100, charcoalYield: 3) },
                new[] { Stack("item-sword", 50) },
                Of((Wood, 4)),
                refineShouldSucceed: (heroId, formulaIndex, callIndex) => callIndex != 1);

            var report = SmithingRun.Execute(connector, Options(50), new SmithingRunTests.NoOpTrace());

            var entry = Assert.Single(report.Entries);
            Assert.Equal(6, entry.Smelted);
            Assert.Equal(2, entry.Refined);
            Assert.Equal(9, connector.ExecuteSmeltCallCount); // 3 refused + 6 executed
            Assert.Equal(44, connector.RemainingOf("item-sword"));
            Assert.True(connector.LowestCharcoalSeen >= 0);
            Assert.Equal(0, connector.GetMaterialStock().Get(Charcoal));
            Assert.Equal(4, report.RefusedActions);
        }

        [Fact]
        public void Execute_PostsOneSmeltedAndOneRefinedMessagePerRun_WithTheRunTotals()
        {
            // SMELT (20 % of 100): 1 charcoal refine + 1 smelt. REFINE: the ore refine. REST SMELT:
            // 1 smelt with the last charcoal. One message each, summed over all phases, the
            // charcoal refine included - the same numbers the report shows.
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 100, charcoalYield: 3) },
                new[] { Stack("item-sword", 50) },
                Of((Wood, 2), (IronOre, 1)));
            var trace = new RecordingTrace();

            var report = SmithingRun.Execute(connector, Options(20), trace);

            var entry = Assert.Single(report.Entries);
            Assert.Equal(2, entry.Smelted);
            Assert.Equal(2, entry.Refined);
            Assert.Equal(new[] { 2 }, trace.SmeltedToScreenCounts);
            Assert.Equal(new[] { 2 }, trace.RefinedToScreenCounts);
        }

        [Fact]
        public void Execute_GuardRulesFromOptions_ProtectHighValueStacksInEveryPhase()
        {
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 300) },
                new[] { Stack("item-cheap", 3, value: 100), Stack("item-pricey", 3, value: 5000) },
                Of((Charcoal, 100)));

            SmithingRun.Execute(connector, Options(20, maxSmeltValue: 1000), new SmithingRunTests.NoOpTrace());

            Assert.Equal(0, connector.RemainingOf("item-cheap"));
            Assert.Equal(3, connector.RemainingOf("item-pricey"));
        }

        [Fact]
        public void Execute_TraceReceivesTheGuardRules_SoBlockReasonsCanBeShown()
        {
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("hero-1", 100) }, new[] { Stack("item-pricey", 1, value: 5000) }, Of((Charcoal, 10)));
            var trace = new RecordingTrace();

            SmithingRun.Execute(connector, Options(100, maxSmeltValue: 1000), trace);

            var candidate = Assert.Single(trace.CandidatesSeen.First());
            Assert.Equal(SmeltBlockReason.AboveValueLimit, SmeltGuard.Evaluate(candidate, trace.RulesSeen.First()));
        }

        private sealed class RecordingTrace : ISmithingTrace
        {
            public readonly List<string> Sections = new List<string>();
            public readonly List<string> Lines = new List<string>();
            public readonly List<IReadOnlyList<SmeltCandidate>> CandidatesSeen = new List<IReadOnlyList<SmeltCandidate>>();
            public readonly List<SmeltGuardRules> RulesSeen = new List<SmeltGuardRules>();
            public readonly List<int> SmeltedToScreenCounts = new List<int>();
            public readonly List<int> RefinedToScreenCounts = new List<int>();

            public void Section(string title) => Sections.Add(title);
            public void Line(string message) => Lines.Add(message);
            public void SmeltedToScreen(int count) => SmeltedToScreenCounts.Add(count);
            public void RefinedToScreen(int count) => RefinedToScreenCounts.Add(count);
            public void SmithPool(IReadOnlyList<SmithSnapshot> smiths) { }
            public void StaminaBudgetHeader(int sharePercent) { }
            public void StaminaBudgetEntry(SmithSnapshot fullSmith, SmithSnapshot budgetedSmith) { }

            public void SmeltCandidates(IReadOnlyList<SmeltCandidate> candidates, SmeltGuardRules rules)
            {
                CandidatesSeen.Add(candidates);
                RulesSeen.Add(rules);
            }

            public void SmeltPlanResult(SmeltPlan plan, IReadOnlyList<SmithSnapshot> smiths, IReadOnlyList<SmeltCandidate> candidates) { }
            public void SmeltedTotals(Dictionary<string, int> smeltedCountByHero, IReadOnlyList<SmithSnapshot> smiths) { }
            public void RefineSmithPool(IReadOnlyList<SmithSnapshot> smiths) { }
            public void MaterialStockSnapshot(string label, MaterialStock stock) { }
            public void RefinePlanResult(RefinePlan plan, IReadOnlyList<SmithSnapshot> smiths) { }
            public void ActionsPerformed(ProofActionLog actions) { }
            public void RunSummary(RunReport report) { }
        }
    }
}
