using System;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// SPEC-SLICE8 Part 1A (AC1-AC6): the preview is computed on simulated state and Execute replays
    /// it. The equivalence test is the safety net: a hand-written copy of the pre-Slice-8 LIVE run
    /// (each phase re-reads the connector) must issue exactly the calls <c>Execute(preview)</c>
    /// does, so the simulation cannot drift from what the game would do.
    /// </summary>
    public class PreviewExecuteTests
    {
        private static SmithSnapshot Smith(string id, int stamina, bool practicalSmelter = false, bool curious = false,
            int smeltCost = 10, int refineCost = 6)
            => new SmithSnapshot(id, id, stamina, 300, smeltCost, refineCost,
                new[] { TestStock.WoodToCharcoal(0, charcoalOut: 3), TestStock.OreToIron1(1), TestStock.Iron1ToIron2(2) },
                hasCuriousSmelter: curious, hasPracticalSmelter: practicalSmelter, hasPracticalRefiner: false);

        // A smelt returns wood (+2) and iron ore (+1) besides eating one charcoal - the full output
        // must reach the simulated stock or later phases would plan against the wrong numbers.
        private static SmeltCandidate Stack(string key, int count, int value = 10, bool opened = false, bool locked = false,
            bool playerCrafted = false, ItemQualityLevel quality = ItemQualityLevel.Common)
            => new SmeltCandidate(key, key, count, locked, value, "tpl", opened, key,
                new[] { 1, 0, 0, 0, 0, 0, 0, 2, -1 }, playerCrafted, quality, false);

        private static SmithingRunOptions Options(int share, int maxValue = 0)
            => new SmithingRunOptions(share, new SmeltGuardRules(maxValue));

        private sealed class Fixture
        {
            public string Name;
            public Func<SmithingRunTests.FakeSmithingConnector> Make;
            public int Share;
            public int MaxValue;
            public bool ExpectsRefusal;

            /// <summary>Exact number of connector calls (smelts + refines) the preview replay issues.</summary>
            public int Calls;

            public int Smelts;
        }

        private static IEnumerable<Fixture> Fixtures()
        {
            yield return new Fixture
            {
                Name = "two smiths, mixed stacks, wood-rich",
                Calls = 22,
                Smelts = 7,
                Share = 50,
                Make = () => new SmithingRunTests.FakeSmithingConnector(
                    new[] { Smith("a", 100, practicalSmelter: true), Smith("b", 80, curious: true) },
                    new[] { Stack("sword", 6, 40, opened: true), Stack("axe", 4, 20), Stack("dagger", 3, 5) },
                    TestStock.Of((TestStock.Wood, 20), (TestStock.IronOre, 3), (TestStock.Charcoal, 2)))
            };
            yield return new Fixture
            {
                Name = "share 0 (no smelting at all)",
                Calls = 9,
                Smelts = 0,
                Share = 0,
                Make = () => new SmithingRunTests.FakeSmithingConnector(
                    new[] { Smith("a", 100) }, new[] { Stack("sword", 6) },
                    TestStock.Of((TestStock.IronOre, 9), (TestStock.Charcoal, 9)))
            };
            yield return new Fixture
            {
                Name = "share 100, stamina does not divide",
                Calls = 3,
                Smelts = 2,
                Share = 100,
                Make = () => new SmithingRunTests.FakeSmithingConnector(
                    new[] { Smith("a", 25), Smith("b", 17, smeltCost: 7) }, new[] { Stack("sword", 9) },
                    TestStock.Of((TestStock.Wood, 8), (TestStock.Charcoal, 1)))
            };
            yield return new Fixture
            {
                Name = "guards and value limit",
                Calls = 8,
                Smelts = 3,
                Share = 100,
                MaxValue = 100,
                Make = () => new SmithingRunTests.FakeSmithingConnector(
                    new[] { Smith("a", 70) },
                    new[]
                    {
                        Stack("locked", 2, locked: true), Stack("crafted", 2, playerCrafted: true),
                        Stack("fine", 2, quality: ItemQualityLevel.Fine), Stack("pricey", 2, value: 500), Stack("plain", 3)
                    },
                    TestStock.Of((TestStock.Wood, 10), (TestStock.Charcoal, 5)))
            };
            yield return new Fixture
            {
                Name = "wood returned by smelts feeds the REFINE phase",
                Calls = 5,
                Smelts = 2,
                Share = 100,
                // No wood in stock at all: the only wood is what the 2 smelts return (+2 each).
                Make = () => new SmithingRunTests.FakeSmithingConnector(
                    new[] { Smith("a", 46, smeltCost: 10, refineCost: 6) }, new[] { Stack("sword", 2) },
                    TestStock.Of((TestStock.Charcoal, 2)))
            };
            yield return new Fixture
            {
                Name = "two stacks of one item with different modifiers",
                Calls = 13,
                Smelts = 3,
                Share = 100,
                Make = () => new SmithingRunTests.FakeSmithingConnector(
                    new[] { Smith("a", 100) },
                    new[]
                    {
                        Stack("sword", 3),
                        new SmeltCandidate("sword", "sword", 2, false, 10, "tpl", false, "sword|fine",
                            new[] { 1, 0, 0, 0, 0, 0, 0, 2, -1 }, false, ItemQualityLevel.Fine, false)
                    },
                    TestStock.Of((TestStock.Charcoal, 9)))
            };
            yield return new Fixture
            {
                Name = "two-input formula with a second output",
                Calls = 4,
                Smelts = 1,
                Share = 20,
                Make = () => new SmithingRunTests.FakeSmithingConnector(
                    new[] { Smith("a", 100, refineCost: 5) }, new[] { Stack("sword", 1) },
                    TestStock.Of((TestStock.Iron2, 6), (TestStock.Charcoal, 6)))
            };
            yield return new Fixture
            {
                Name = "a refused action (one-click retry)",
                Calls = 13,
                Smelts = 4,
                Share = 100,
                ExpectsRefusal = true,
                Make = () => new SmithingRunTests.FakeSmithingConnector(
                    new[] { Smith("a", 100) }, new[] { Stack("sword", 4) },
                    TestStock.Of((TestStock.Charcoal, 9)),
                    smeltShouldSucceed: (hero, key, call) => call != 2)
            };
            yield return new Fixture
            {
                Name = "no charcoal, no wood",
                Calls = 0,
                Smelts = 0,
                Share = 100,
                Make = () => new SmithingRunTests.FakeSmithingConnector(
                    new[] { Smith("a", 100) }, new[] { Stack("sword", 5) }, TestStock.Of((TestStock.IronOre, 4)))
            };
        }

        // The pre-Slice-8 run, reproduced from the public planners: every phase re-reads the live
        // connector. Kept ONLY as the oracle for the equivalence test below.
        private static void LegacyLiveRun(ISmithingConnector c, SmithingRunOptions options)
        {
            LegacySmeltPhase(c, c.GetSmiths().Select(s => SmithSnapshot.ForSmeltShare(s, options.SmeltSharePercent)).ToList(), options);

            RefinePlan refine = RefinePlanner.Plan(c.GetSmiths(), c.GetMaterialStock(), null);
            foreach (RefineAction action in refine.Actions)
            {
                c.ExecuteRefine(action.HeroId, action.FormulaIndex);
            }

            if (options.SmeltSharePercent > 0)
            {
                IReadOnlyList<SmithSnapshot> smiths = c.GetSmiths();
                if (smiths.Any(s => s.Capacity > 0))
                {
                    LegacySmeltPhase(c, smiths, options);
                }
            }
        }

        private static void LegacySmeltPhase(ISmithingConnector c, IReadOnlyList<SmithSnapshot> smiths, SmithingRunOptions options)
        {
            SmeltPlan plan = SmeltPlanner.Plan(smiths, c.GetSmeltCandidates(), c.GetMaterialStock(), options.GuardRules);
            foreach (RefineAction action in plan.CharcoalActions)
            {
                c.ExecuteRefine(action.HeroId, action.FormulaIndex);
            }

            foreach (SmeltAction action in plan.Actions)
            {
                c.ExecuteSmelt(action.HeroId, action.StackKey);
            }
        }

        [Fact]
        public void Execute_Preview_IssuesExactlyTheCallsOfTheOldLiveRun()
        {
            foreach (Fixture fixture in Fixtures().Where(f => !f.ExpectsRefusal))
            {
                SmithingRunTests.FakeSmithingConnector live = fixture.Make();
                LegacyLiveRun(live, Options(fixture.Share, fixture.MaxValue));

                SmithingRunTests.FakeSmithingConnector replay = fixture.Make();
                RunPreview preview = SmithingRun.Preview(replay, Options(fixture.Share, fixture.MaxValue), new SmithingRunTests.NoOpTrace());
                RunOutcome outcome = SmithingRun.Execute(replay, preview, new SmithingRunTests.NoOpTrace());

                Assert.False(outcome.IsStale);
                Assert.Equal(live.CallLog, replay.CallLog);
            }
        }

        [Fact]
        public void OneClick_IssuesTheExpectedNumberOfCallsPerFixture()
        {
            foreach (Fixture fixture in Fixtures())
            {
                SmithingRunTests.FakeSmithingConnector connector = fixture.Make();
                RunReport report = SmithingRun.Execute(connector, Options(fixture.Share, fixture.MaxValue), new SmithingRunTests.NoOpTrace());

                Assert.True(fixture.Calls == connector.CallLog.Count, fixture.Name + ": " + connector.CallLog.Count + " calls");
                Assert.True(fixture.Smelts == connector.CallLog.Count(c => c.StartsWith("smelt")), fixture.Name + " smelts");
                Assert.True(connector.LowestCharcoalSeen >= 0, fixture.Name);
                Assert.Equal(fixture.ExpectsRefusal, report.RefusedActions > 0);
            }
        }

        [Fact]
        public void OneClick_RetriesOnceAtMost_AndReportsAnAllRefusedRunAsRefusedNotAsNothingToDo()
        {
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("a", 100) }, new[] { Stack("sword", 4) }, TestStock.Of((TestStock.Charcoal, 9)),
                smeltShouldSucceed: (hero, key, call) => false);

            RunReport report = SmithingRun.Execute(connector, Options(100), new SmithingRunTests.NoOpTrace());

            Assert.Equal(8, connector.ExecuteSmeltCallCount); // 4 planned, 4 again in the single retry, never a third pass
            Assert.True(report.NothingHappened);
            // The plan also contains refines of wood only the SIMULATED smelts would have returned;
            // the game refuses those too, so everything planned (both passes) is refused.
            Assert.True(report.PlannedActions >= 8);
            Assert.Equal(report.PlannedActions, report.RefusedActions);
        }

        [Fact]
        public void Execute_WithDeclaredCostsBelowTheRealOnes_NeverOverspendsAndNeverSmeltsWithoutCharcoal()
        {
            // The plan assumes 10 stamina per smelt, the "game" charges 15: the connector's live
            // stamina guard must refuse once the real stamina is gone.
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("a", 100) }, new[] { Stack("sword", 20) }, TestStock.Of((TestStock.Charcoal, 3)),
                actualSmeltStaminaCost: 15);

            SmithingRun.Execute(connector, Options(100), new SmithingRunTests.NoOpTrace());

            Assert.True(connector.GetSmiths().Single().Stamina >= 0);
            Assert.True(connector.CallLog.Count(c => c.StartsWith("smelt")) <= 6); // 100 / 15
            Assert.True(connector.LowestCharcoalSeen >= 0);
        }

        [Fact]
        public void RunState_Apply_ThrowsOnActionsThePlannersCanNeverProduce()
        {
            var state = new RunState(new[] { Smith("a", 12) }, new[] { Stack("sword", 1) }, TestStock.Of((TestStock.Charcoal, 1)));

            Assert.Throws<InvalidOperationException>(() => state.Apply(new SmeltAction("ghost", "sword", SmeltRoutingReason.FallbackNoPerkedSmith)));
            Assert.Throws<InvalidOperationException>(() => state.Apply(new SmeltAction("a", "nothing", SmeltRoutingReason.FallbackNoPerkedSmith)));
            Assert.Throws<InvalidOperationException>(() => state.Apply(new RefineAction("a", 99, RefineRoutingReason.OnlyCandidate)));
            // No wood: the formula would take wood below 0.
            Assert.Throws<InvalidOperationException>(() => state.Apply(new RefineAction("a", 0, RefineRoutingReason.OnlyCandidate)));

            RunState afterOne = state.Apply(new SmeltAction("a", "sword", SmeltRoutingReason.FallbackNoPerkedSmith));
            // Stack is empty now, stamina 2 < 10 and charcoal 0.
            Assert.Throws<InvalidOperationException>(() => afterOne.Apply(new SmeltAction("a", "sword", SmeltRoutingReason.FallbackNoPerkedSmith)));
            var poor = new RunState(new[] { Smith("a", 5) }, new[] { Stack("sword", 1) }, TestStock.Of((TestStock.Charcoal, 1)));
            Assert.Throws<InvalidOperationException>(() => poor.Apply(new SmeltAction("a", "sword", SmeltRoutingReason.FallbackNoPerkedSmith)));
            var noCharcoal = new RunState(new[] { Smith("a", 50) }, new[] { Stack("sword", 1) }, TestStock.Of());
            Assert.Throws<InvalidOperationException>(() => noCharcoal.Apply(new SmeltAction("a", "sword", SmeltRoutingReason.FallbackNoPerkedSmith)));
        }

        [Fact]
        public void Fingerprint_IgnoresStackOrder_ButSeesCostsFormulasAndOutputs()
        {
            SmithSnapshot a = Smith("a", 100);
            SmeltCandidate x = Stack("x", 2);
            SmeltCandidate y = Stack("y", 3);
            MaterialStock stock = TestStock.Of((TestStock.Charcoal, 1));
            string reference = RunFingerprint.Of(new RunState(new[] { a }, new[] { x, y }, stock));

            Assert.Equal(reference, RunFingerprint.Of(new RunState(new[] { a }, new[] { y, x }, stock)));
            Assert.NotEqual(reference, RunFingerprint.Of(new RunState(new[] { Smith("a", 100, smeltCost: 9) }, new[] { x, y }, stock)));
            Assert.NotEqual(reference, RunFingerprint.Of(new RunState(new[] { Smith("a", 100, refineCost: 5) }, new[] { x, y }, stock)));
            SmithSnapshot otherFormulas = new SmithSnapshot("a", "a", 100, 300, 10, 6, new[] { TestStock.WoodToCharcoal(0, charcoalOut: 1), TestStock.OreToIron1(1), TestStock.Iron1ToIron2(2) });
            Assert.NotEqual(reference, RunFingerprint.Of(new RunState(new[] { otherFormulas }, new[] { x, y }, stock)));
            SmeltCandidate otherOutput = new SmeltCandidate("x", "x", 2, false, 10, "tpl", false, "x", new[] { 0, 0, 0, 0, 0, 0, 0, 3, -1 }, false, ItemQualityLevel.Common, false);
            Assert.NotEqual(reference, RunFingerprint.Of(new RunState(new[] { a }, new[] { otherOutput, y }, stock)));
        }

        [Fact]
        public void Execute_WithChangedOptions_IsStaleAndExecutesNothing()
        {
            SmithingRunTests.FakeSmithingConnector connector = Fixtures().First().Make();
            RunPreview preview = SmithingRun.Preview(connector, Options(50, 200), new SmithingRunTests.NoOpTrace());
            Assert.Equal(50, preview.Options.SmeltSharePercent);
            Assert.Equal(200, preview.Options.GuardRules.MaxSmeltValue);

            Assert.True(SmithingRun.Execute(connector, preview, Options(60, 200), new SmithingRunTests.NoOpTrace()).IsStale);
            Assert.True(SmithingRun.Execute(connector, preview, Options(50, 100), new SmithingRunTests.NoOpTrace()).IsStale);
            Assert.Empty(connector.CallLog);

            Assert.False(SmithingRun.Execute(connector, preview, Options(50, 200), new SmithingRunTests.NoOpTrace()).IsStale);
            Assert.NotEmpty(connector.CallLog);
        }

        [Theory]
        [InlineData(SmeltQualityProtection.Fine, true)]
        [InlineData(SmeltQualityProtection.Legendary, true)]
        [InlineData(SmeltQualityProtection.None, true)]
        [InlineData(SmeltQualityProtection.Masterwork, false)]
        public void Execute_WithChangedSmeltProtection_IsStaleAndExecutesNothing(SmeltQualityProtection protection, bool keepCrafted)
        {
            SmithingRunTests.FakeSmithingConnector connector = Fixtures().First().Make();
            SmithingRunOptions planned = new SmithingRunOptions(50, new SmeltGuardRules(0, SmeltQualityProtection.Masterwork, true));
            RunPreview preview = SmithingRun.Preview(connector, planned, new SmithingRunTests.NoOpTrace());
            var changed = new SmithingRunOptions(50, new SmeltGuardRules(0, protection, keepCrafted));

            Assert.True(SmithingRun.Execute(connector, preview, changed, new SmithingRunTests.NoOpTrace()).IsStale);
            Assert.Empty(connector.CallLog);
            Assert.False(SmithingRun.Execute(connector, preview, planned, new SmithingRunTests.NoOpTrace()).IsStale);
        }

        private static SmithingRunOptions Policy(RefineGoal goal, int target, int reserve)
            => new SmithingRunOptions(50, new SmeltGuardRules(0), new RefinePolicy(goal, target, reserve));

        [Fact]
        public void Execute_WithChangedRefinePolicy_IsStaleAndExecutesNothing()
        {
            SmithingRunTests.FakeSmithingConnector connector = Fixtures().First().Make();
            RunPreview preview = SmithingRun.Preview(connector, Policy(RefineGoal.Balanced, 10, 5), new SmithingRunTests.NoOpTrace());

            Assert.True(SmithingRun.Execute(connector, preview, Policy(RefineGoal.HighestTier, 10, 5), new SmithingRunTests.NoOpTrace()).IsStale);
            Assert.True(SmithingRun.Execute(connector, preview, Policy(RefineGoal.Balanced, 11, 5), new SmithingRunTests.NoOpTrace()).IsStale);
            Assert.True(SmithingRun.Execute(connector, preview, Policy(RefineGoal.Balanced, 10, 4), new SmithingRunTests.NoOpTrace()).IsStale);
            Assert.Empty(connector.CallLog);

            Assert.False(SmithingRun.Execute(connector, preview, Policy(RefineGoal.Balanced, 10, 5), new SmithingRunTests.NoOpTrace()).IsStale);
        }

        [Fact]
        public void Execute_TheTargetDoesNotMatter_UnderHighestTier()
        {
            SmithingRunTests.FakeSmithingConnector connector = Fixtures().First().Make();
            RunPreview preview = SmithingRun.Preview(connector, Policy(RefineGoal.HighestTier, 10, 0), new SmithingRunTests.NoOpTrace());

            Assert.False(SmithingRun.Execute(connector, preview, Policy(RefineGoal.HighestTier, 30, 0), new SmithingRunTests.NoOpTrace()).IsStale);
            Assert.True(SmithingRun.Execute(connector, preview, Policy(RefineGoal.HighestTier, 30, 1), new SmithingRunTests.NoOpTrace()).IsStale);
        }

        [Fact]
        public void Overview_ShowsTheQualityOfBlockedStacks()
        {
            Fixture fixture = Fixtures().First(f => f.Name.StartsWith("two stacks"));
            OverviewPresentation view = OverviewPresentation.From(SmithingRun.Preview(fixture.Make(), Options(100), new SmithingRunTests.NoOpTrace()));

            Assert.Contains(view.Blocked, b => b.StackName == "sword" && b.Quality == ItemQualityLevel.Fine);
        }

        [Fact]
        public void Preview_CallsNoExecute_AndIsRepeatable()
        {
            foreach (Fixture fixture in Fixtures())
            {
                SmithingRunTests.FakeSmithingConnector connector = fixture.Make();
                RunPreview first = SmithingRun.Preview(connector, Options(fixture.Share, fixture.MaxValue), new SmithingRunTests.NoOpTrace());
                RunPreview second = SmithingRun.Preview(connector, Options(fixture.Share, fixture.MaxValue), new SmithingRunTests.NoOpTrace());

                Assert.Empty(connector.CallLog);
                Assert.Equal(0, connector.ExecuteSmeltCallCount);
                Assert.Equal(Describe(first), Describe(second));
            }
        }

        [Fact]
        public void Execute_OnUnchangedState_CallsThePreviewsActionsInOrder_AndEndsAtPreviewAfter()
        {
            foreach (Fixture fixture in Fixtures().Where(f => !f.ExpectsRefusal))
            {
                SmithingRunTests.FakeSmithingConnector connector = fixture.Make();
                RunPreview preview = SmithingRun.Preview(connector, Options(fixture.Share, fixture.MaxValue), new SmithingRunTests.NoOpTrace());

                SmithingRun.Execute(connector, preview, new SmithingRunTests.NoOpTrace());

                Assert.Equal(ExpectedCalls(preview), connector.CallLog);
                RunState live = RunState.Read(connector);
                Assert.Equal(RunFingerprint.Of(preview.After), RunFingerprint.Of(live));
            }
        }

        [Fact]
        public void Fingerprint_ChangesOnAnyChangeOfStaminaStackCountLockOrMaterial()
        {
            RunState baseline = new RunState(new[] { Smith("a", 100) }, new[] { Stack("sword", 3) }, TestStock.Of((TestStock.Wood, 4)));
            string reference = RunFingerprint.Of(baseline);

            Assert.Equal(reference, RunFingerprint.Of(new RunState(new[] { Smith("a", 100) }, new[] { Stack("sword", 3) }, TestStock.Of((TestStock.Wood, 4)))));
            Assert.NotEqual(reference, RunFingerprint.Of(new RunState(new[] { Smith("a", 99) }, new[] { Stack("sword", 3) }, TestStock.Of((TestStock.Wood, 4)))));
            Assert.NotEqual(reference, RunFingerprint.Of(new RunState(new[] { Smith("a", 100) }, new[] { Stack("sword", 2) }, TestStock.Of((TestStock.Wood, 4)))));
            Assert.NotEqual(reference, RunFingerprint.Of(new RunState(new[] { Smith("a", 100) }, new[] { Stack("sword", 3, locked: true) }, TestStock.Of((TestStock.Wood, 4)))));
            Assert.NotEqual(reference, RunFingerprint.Of(new RunState(new[] { Smith("a", 100) }, new[] { Stack("sword", 3) }, TestStock.Of((TestStock.Wood, 5)))));
        }

        [Fact]
        public void Execute_WhenTheStateChangedSincePreview_ReturnsStaleAndExecutesNothing()
        {
            SmithingRunTests.FakeSmithingConnector connector = Fixtures().First().Make();
            RunPreview preview = SmithingRun.Preview(connector, Options(50), new SmithingRunTests.NoOpTrace());
            connector.ExecuteSmelt("a", "dagger"); // the player did something in between
            int callsBefore = connector.CallLog.Count;

            RunOutcome outcome = SmithingRun.Execute(connector, preview, new SmithingRunTests.NoOpTrace());

            Assert.True(outcome.IsStale);
            Assert.Null(outcome.Report);
            Assert.Equal(callsBefore, connector.CallLog.Count);
        }

        [Fact]
        public void Preview_EveryBlockedStackIsListedWithItsReason_AndNeverPlanned()
        {
            Fixture fixture = Fixtures().First(f => f.Name.StartsWith("guards"));
            RunPreview preview = SmithingRun.Preview(fixture.Make(), Options(fixture.Share, fixture.MaxValue), new SmithingRunTests.NoOpTrace());

            Dictionary<string, SmeltBlockReason> blocked = preview.Blocked.ToDictionary(b => b.Candidate.StackKey, b => b.Reason);
            Assert.Equal(SmeltBlockReason.Locked, blocked["locked"]);
            Assert.Equal(SmeltBlockReason.PlayerCrafted, blocked["crafted"]);
            Assert.Equal(SmeltBlockReason.ProtectedQuality, blocked["fine"]);
            Assert.Equal(SmeltBlockReason.AboveValueLimit, blocked["pricey"]);
            Assert.Equal(4, blocked.Count);

            IEnumerable<string> planned = preview.Smelt.Actions.Concat(preview.Rest.Actions).Select(a => a.StackKey);
            Assert.DoesNotContain(planned, key => blocked.ContainsKey(key));
        }

        [Fact]
        public void Overview_StaminaAfterIsNowMinusCosts_AndEveryActionCarriesItsReasonKey()
        {
            Fixture fixture = Fixtures().First();
            RunPreview preview = SmithingRun.Preview(fixture.Make(), Options(fixture.Share), new SmithingRunTests.NoOpTrace());

            OverviewPresentation view = OverviewPresentation.From(preview);

            foreach (OverviewSmith smith in view.Smiths)
            {
                SmithSnapshot before = preview.Before.Smiths.First(s => s.HeroId == smith.HeroId);
                SmithSnapshot after = preview.After.Smiths.First(s => s.HeroId == smith.HeroId);
                Assert.Equal(before.Stamina, smith.StaminaNow);
                Assert.Equal(smith.StaminaNow - smith.Actions.Sum(a => a.StaminaCost), smith.StaminaAfter);
                Assert.Equal(after.Stamina, smith.StaminaAfter);
            }

            int planned = preview.Smelt.Actions.Count + preview.Smelt.CharcoalActions.Count + preview.Refine.Actions.Count
                + preview.Rest.Actions.Count + preview.Rest.CharcoalActions.Count;
            Assert.Equal(planned, view.Smiths.Sum(s => s.Actions.Count));
            Assert.NotEmpty(preview.Smelt.CharcoalActions);

            IEnumerable<OverviewAction> all = view.Smiths.SelectMany(s => s.Actions).ToList();
            Assert.All(all.Where(a => a.VerbKey == "Smelt"), a => Assert.True(Enum.IsDefined(typeof(SmeltRoutingReason), Enum.Parse(typeof(SmeltRoutingReason), a.ReasonKey))));
            Assert.All(all.Where(a => a.Phase == OverviewPhase.Refine), a => Assert.True(Enum.IsDefined(typeof(RefineRoutingReason), Enum.Parse(typeof(RefineRoutingReason), a.ReasonKey))));
            Assert.All(all.Where(a => a.VerbKey == "Refine" && a.Phase != OverviewPhase.Refine),
                a => Assert.Equal(OverviewPresentation.CharcoalForSmeltingKey, a.ReasonKey));
            Assert.All(view.Materials, m => Assert.Equal(preview.After.Stock.Get(m.Ordinal), m.After));
            Assert.Equal(9, view.Materials.Count);
        }

        [Fact]
        public void Overview_ReportsBlockedStacksWithTheEnumNameAsKey_AndFlagsAnEmptyPlan()
        {
            Fixture guards = Fixtures().First(f => f.Name.StartsWith("guards"));
            OverviewPresentation view = OverviewPresentation.From(SmithingRun.Preview(guards.Make(), Options(guards.Share, guards.MaxValue), new SmithingRunTests.NoOpTrace()));
            Assert.Contains(view.Blocked, b => b.StackName == "locked" && b.Count == 2 && b.ReasonKey == "Locked");
            Assert.False(view.IsEmpty);

            var idle = new SmithingRunTests.FakeSmithingConnector(new[] { Smith("a", 0) }, new SmeltCandidate[0]);
            Assert.True(OverviewPresentation.From(SmithingRun.Preview(idle, Options(100), new SmithingRunTests.NoOpTrace())).IsEmpty);
        }

        private static List<string> ExpectedCalls(RunPreview preview)
        {
            var calls = new List<string>();
            foreach (SmeltPlan plan in new[] { preview.Smelt })
            {
                Add(calls, plan);
            }

            calls.AddRange(preview.Refine.Actions.Select(a => "refine:" + a.HeroId + ":" + a.FormulaIndex));
            Add(calls, preview.Rest);
            return calls;
        }

        private static void Add(List<string> calls, SmeltPlan plan)
        {
            calls.AddRange(plan.CharcoalActions.Select(a => "refine:" + a.HeroId + ":" + a.FormulaIndex));
            calls.AddRange(plan.Actions.Select(a => "smelt:" + a.HeroId + ":" + a.StackKey));
        }

        private static string Describe(RunPreview preview)
        {
            var calls = ExpectedCalls(preview);
            return preview.Fingerprint + "|" + string.Join(",", calls) + "|" + RunFingerprint.Of(preview.After)
                + "|" + string.Join(",", preview.Blocked.Select(b => b.Candidate.StackKey + b.Reason));
        }
    }
}
