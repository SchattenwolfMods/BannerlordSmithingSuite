using System;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Tests for <c>SmithingSuite.Logic.SmithingRun</c> (Refactor A). Before this refactor, the
    /// two-phase run orchestration lived in SmithingBehavior, which the test project cannot
    /// compile (it references TaleWorlds.*) - so none of these were possible, and the one
    /// composition bug this mod actually shipped in-game (smelting spent all stamina, leaving
    /// refining nothing) went undetected by 87 otherwise-green tests. Each test here targets
    /// exactly the class of bug that one was.
    /// </summary>
    public class SmithingRunTests
    {
        private static SmithSnapshot Smith(
            string heroId,
            int stamina,
            int smeltEnergyCost,
            int refineEnergyCost = 0,
            IReadOnlyList<RefineFormulaSnapshot> refineFormulas = null)
            => new SmithSnapshot(
                heroId, name: heroId, stamina: stamina, maxStamina: 100,
                smeltEnergyCost: smeltEnergyCost, refineEnergyCost: refineEnergyCost, refineFormulas: refineFormulas);

        private static SmithingRunOptions Share(int smeltSharePercent)
            => new SmithingRunOptions(smeltSharePercent, SmeltGuardRules.Default);

        private static SmeltCandidate Candidate(string itemId, int count)
            => new SmeltCandidate(itemId, name: itemId, count: count, isLocked: false);

        // Ore (0) -> Iron1 (1), 1-for-1, no second input/output - just enough for RefinePlanner to
        // keep finding an applicable formula for as many actions as the smith has capacity for.
        private static RefineFormulaSnapshot OreToIron1()
            => new RefineFormulaSnapshot(formulaIndex: 0, input1: 0, input1Count: 1, input2: 0, input2Count: 0,
                output: 1, outputCount: 1, output2: 0, output2Count: 0);

        [Fact]
        public void Execute_SmeltShareIsRespected_AndRefiningConsequentlyGetsNonZeroCapacity()
        {
            // This is the Slice 6 regression, reproduced directly: a smith with abundant smelt
            // supply and abundant refine capability. At smeltSharePercent=50, smelting must spend
            // at most half of the smith's stamina - leaving the other half for refining to plan
            // (and execute) against, instead of the old bug where smelting spent everything and
            // refining got the integer-division remainder (usually 0).
            var smith = Smith("hero-1", stamina: 100, smeltEnergyCost: 10, refineEnergyCost: 10, refineFormulas: new[] { OreToIron1() });
            var stock = new MaterialStock();
            stock.Set(0, 1000); // ample ore - refining is never blocked by material supply here
            stock.Set(8, 1000); // ample charcoal - smelting (Slice 7) is never blocked by it either

            var connector = new FakeSmithingConnector(new[] { smith }, new[] { Candidate("item-sword", count: 100) }, stock);

            var report = SmithingRun.Execute(connector, Share(50), new NoOpTrace());

            var entry = Assert.Single(report.Entries);
            Assert.True(entry.Smelted <= 5, "smelting must never exceed floor(100 * 50% / 10) = 5 actions");
            Assert.True(entry.Refined > 0, "refining must get non-zero capacity once smelting is budgeted to its share");
        }

        [Fact]
        public void Preview_RefinePhasePlansAgainstThePostSmeltState_NotThePreSmeltOne()
        {
            // 100 stamina, share 50 %: smelting plans 5 smelts (50 stamina). The REFINE plan must
            // be built from the stamina smelting LEAVES (50 -> 4 refines at cost 10, the game wants
            // more than 10 before each), not from the pre-smelt 100 (9 refines) - the simulated
            // state, not the first read, feeds phase two.
            var smith = Smith("hero-1", stamina: 100, smeltEnergyCost: 10, refineEnergyCost: 10, refineFormulas: new[] { OreToIron1() });
            var connector = new FakeSmithingConnector(
                new[] { smith },
                new[] { Candidate("item-sword", count: 5) },
                TestStock.Of((0, 1000), (TestStock.Charcoal, 100000)));

            RunPreview preview = SmithingRun.Preview(connector, Share(50), new NoOpTrace());

            Assert.Equal(5, preview.Smelt.Actions.Count);
            Assert.Equal(4, preview.Refine.Actions.Count);
            Assert.Equal(0, connector.ExecuteSmeltCallCount);
        }

        [Fact]
        public void Execute_AFailedExecuteSmeltIsNotCounted_AndDoesNotAbortRemainingActions()
        {
            var smith = Smith("hero-1", stamina: 100, smeltEnergyCost: 10);
            var connector = new FakeSmithingConnector(
                new[] { smith },
                new[] { Candidate("item-sword", count: 3) },
                stock: TestStock.AmpleCharcoal(),
                smeltShouldSucceed: (heroId, stackKey, callIndex) => callIndex != 2);

            var report = SmithingRun.Execute(connector, Share(100), new NoOpTrace());

            // The preview plans 3 smelts, all 3 are attempted (not aborted after the failure), 2
            // succeed. The failed one left its item in the roster, so the one-click retry plans it
            // once more: 4 calls, 3 counted. Counting the failure would give 4.
            Assert.Equal(4, connector.ExecuteSmeltCallCount);
            var entry = Assert.Single(report.Entries);
            Assert.Equal(3, entry.Smelted);
            Assert.Equal(1, report.RefusedActions);
        }

        [Fact]
        public void Execute_NothingHappenedIsTrueExactlyWhenBothPhasesProducedZeroActions()
        {
            var smith = Smith("hero-1", stamina: 100, smeltEnergyCost: 10);
            var connectorWithNothingToDo = new FakeSmithingConnector(new[] { smith }, new SmeltCandidate[0]);

            var emptyReport = SmithingRun.Execute(connectorWithNothingToDo, Share(50), new NoOpTrace());

            Assert.True(emptyReport.NothingHappened);
            Assert.Empty(emptyReport.Entries);

            var connectorWithWork = new FakeSmithingConnector(new[] { smith }, new[] { Candidate("item-sword", count: 1) }, TestStock.AmpleCharcoal());

            var nonEmptyReport = SmithingRun.Execute(connectorWithWork, Share(100), new NoOpTrace());

            Assert.False(nonEmptyReport.NothingHappened);
            Assert.NotEmpty(nonEmptyReport.Entries);
        }

        [Fact]
        public void Execute_StaminaSpentComesFromBeforeAfterSnapshots_NotFromPlannedCost()
        {
            // The smith's declared smeltEnergyCost (10) is what the PLAN is built against, but the
            // connector's actual execution deducts a different amount (7) per successful smelt -
            // simulating any real-world discrepancy between planned and actually-spent stamina.
            // staminaSpent on the report must reflect the ACTUAL delta, not planned cost * count.
            var smith = Smith("hero-1", stamina: 100, smeltEnergyCost: 10);
            var connector = new FakeSmithingConnector(
                new[] { smith },
                new[] { Candidate("item-sword", count: 2) },
                stock: TestStock.AmpleCharcoal(),
                actualSmeltStaminaCost: 7);

            var report = SmithingRun.Execute(connector, Share(100), new NoOpTrace());

            var entry = Assert.Single(report.Entries);
            Assert.Equal(2, entry.Smelted);
            Assert.Equal(14, entry.StaminaSpent); // actual: 2 * 7, NOT the planned 2 * 10 = 20
        }

        /// <summary>No-op <see cref="ISmithingTrace"/> - these tests assert on <see cref="RunReport"/>, not on logging.</summary>
        internal class NoOpTrace : ISmithingTrace
        {
            public void Section(string title) { }
            public void Line(string message) { }
            public void SmeltedToScreen(int count) { }
            public void RefinedToScreen(int count) { }
            public void SmithPool(IReadOnlyList<SmithSnapshot> smiths) { }
            public void StaminaBudgetHeader(int sharePercent) { }
            public void StaminaBudgetEntry(SmithSnapshot fullSmith, SmithSnapshot budgetedSmith) { }
            public void SmeltCandidates(IReadOnlyList<SmeltCandidate> candidates, SmeltGuardRules rules) { }
            public void SmeltPlanResult(SmeltPlan plan, IReadOnlyList<SmithSnapshot> smiths, IReadOnlyList<SmeltCandidate> candidates) { }
            public void SmeltedTotals(Dictionary<string, int> smeltedCountByHero, IReadOnlyList<SmithSnapshot> smiths) { }
            public void RefineSmithPool(IReadOnlyList<SmithSnapshot> smiths) { }
            public void MaterialStockSnapshot(string label, MaterialStock stock) { }
            public void RefinePlanResult(RefinePlan plan, IReadOnlyList<SmithSnapshot> smiths) { }
            public virtual void ActionsPerformed(ProofActionLog actions) { }
            public void RunSummary(RunReport report) { }
        }

        /// <summary>
        /// A stateful fake connector: tracks per-hero stamina, per-stack remaining count and the
        /// material stock, mutating them as smelt/refine actions execute - so a later
        /// GetSmiths()/GetSmeltCandidates()/GetMaterialStock() call naturally reflects everything
        /// executed so far, exactly like the real connector would. ExecuteSmelt mirrors the real
        /// connector's hard guards: it refuses when stamina or live charcoal would not cover it.
        /// </summary>
        internal sealed class FakeSmithingConnector : ISmithingConnector
        {
            private readonly Dictionary<string, SmithSnapshot> _templates = new Dictionary<string, SmithSnapshot>();
            private readonly Dictionary<string, int> _stamina = new Dictionary<string, int>();
            private readonly Dictionary<string, int> _candidateRemaining = new Dictionary<string, int>();
            private readonly List<SmeltCandidate> _candidateTemplates;
            private readonly MaterialStock _stock;
            private readonly int? _actualSmeltStaminaCost;
            private readonly Func<string, string, int, bool> _smeltShouldSucceed;
            private readonly Func<string, int, int, bool> _refineShouldSucceed;
            private int _smeltCallIndex;
            private int _refineCallIndex;

            public int ExecuteSmeltCallCount;
            public int GetSmeltCandidatesCallCount;
            public int LowestCharcoalSeen = int.MaxValue;

            /// <summary>Every executed call in order, e.g. "refine:hero-1:0" or "smelt:hero-1:item".</summary>
            public readonly List<string> CallLog = new List<string>();

            public FakeSmithingConnector(
                IEnumerable<SmithSnapshot> smiths,
                IEnumerable<SmeltCandidate> candidates,
                MaterialStock stock = null,
                int? actualSmeltStaminaCost = null,
                Func<string, string, int, bool> smeltShouldSucceed = null,
                Func<string, int, int, bool> refineShouldSucceed = null)
            {
                foreach (var smith in smiths)
                {
                    _templates[smith.HeroId] = smith;
                    _stamina[smith.HeroId] = smith.Stamina;
                }

                _candidateTemplates = candidates.ToList();
                foreach (var candidate in _candidateTemplates)
                {
                    _candidateRemaining[candidate.StackKey] = candidate.Count;
                }

                _stock = stock ?? new MaterialStock();
                _actualSmeltStaminaCost = actualSmeltStaminaCost;
                _smeltShouldSucceed = smeltShouldSucceed ?? ((heroId, stackKey, callIndex) => true);
                _refineShouldSucceed = refineShouldSucceed ?? ((heroId, formulaIndex, callIndex) => true);
                TrackCharcoal();
            }

            public int RemainingOf(string stackKey) => _candidateRemaining[stackKey];

            public IReadOnlyList<SmithSnapshot> GetSmiths()
            {
                var result = new List<SmithSnapshot>();
                foreach (var template in _templates.Values)
                {
                    result.Add(new SmithSnapshot(
                        template.HeroId, template.Name, _stamina[template.HeroId], template.MaxStamina,
                        template.SmeltEnergyCost, template.RefineEnergyCost, template.RefineFormulas,
                        template.HasCuriousSmelter, template.HasPracticalSmelter, template.HasPracticalRefiner));
                }

                return result;
            }

            public IReadOnlyList<SmeltCandidate> GetSmeltCandidates()
            {
                GetSmeltCandidatesCallCount++;
                var result = new List<SmeltCandidate>();
                foreach (var candidate in _candidateTemplates)
                {
                    int remaining = _candidateRemaining[candidate.StackKey];
                    if (remaining > 0)
                    {
                        result.Add(new SmeltCandidate(candidate.ItemId, candidate.Name, remaining, candidate.IsLocked,
                            candidate.Value, candidate.TemplateId, candidate.TemplateHasUnopenedParts,
                            candidate.StackKey, candidate.Output.ToArray(), candidate.IsPlayerCrafted, candidate.Quality, candidate.IsNotMerchandise));
                    }
                }

                return result;
            }

            public bool ExecuteSmelt(string heroId, string stackKey)
            {
                ExecuteSmeltCallCount++;
                _smeltCallIndex++;

                if (!_smeltShouldSucceed(heroId, stackKey, _smeltCallIndex))
                {
                    return false;
                }

                int cost = _actualSmeltStaminaCost ?? _templates[heroId].SmeltEnergyCost;
                if (_stamina[heroId] <= SmithSnapshot.VanillaStaminaFloor || _stamina[heroId] < cost)
                {
                    return false;
                }

                var candidate = _candidateTemplates.First(c => c.StackKey == stackKey);
                if (_candidateRemaining[stackKey] <= 0 || _stock.Get(TestStock.Charcoal) + candidate.CharcoalDelta < 0)
                {
                    return false;
                }

                _stamina[heroId] -= cost;
                _candidateRemaining[stackKey]--;
                for (int material = 0; material < candidate.Output.Count; material++)
                {
                    _stock.Set(material, _stock.Get(material) + candidate.Output[material]);
                }

                TrackCharcoal();
                CallLog.Add("smelt:" + heroId + ":" + stackKey);
                return true;
            }

            public MaterialStock GetMaterialStock() => _stock.Clone();

            public bool ExecuteRefine(string heroId, int formulaIndex)
            {
                _refineCallIndex++;
                if (!_refineShouldSucceed(heroId, formulaIndex, _refineCallIndex))
                {
                    return false;
                }

                var smith = _templates[heroId];
                if (formulaIndex < 0 || formulaIndex >= smith.RefineFormulas.Count)
                {
                    return false;
                }

                var formula = smith.RefineFormulas[formulaIndex];
                if (_stamina[heroId] <= SmithSnapshot.VanillaStaminaFloor || _stamina[heroId] < smith.RefineEnergyCost
                    || !_stock.CanApply(formula, null))
                {
                    return false;
                }

                _stamina[heroId] -= smith.RefineEnergyCost;
                _stock.Apply(formula);
                TrackCharcoal();
                CallLog.Add("refine:" + heroId + ":" + formulaIndex);
                return true;
            }

            public void Report(string message, ReportTone tone = ReportTone.Neutral)
            {
            }

            private void TrackCharcoal()
            {
                LowestCharcoalSeen = Math.Min(LowestCharcoalSeen, _stock.Get(TestStock.Charcoal));
            }
        }
    }
}
