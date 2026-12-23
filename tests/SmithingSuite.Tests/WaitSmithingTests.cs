using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>Smithing while waiting (T-0708), engine-free half: gate, stamina floor, action budget, silent trace, summary, fail-safe.</summary>
    public class WaitSmithingTests
    {
        // ---- gate ----

        private static WaitGateInput Input(bool enabled = true, bool waiting = true, bool menu = true, bool town = true, bool craft = true,
            bool siege = false, bool screen = false, bool selfDisabled = false)
            => new WaitGateInput(enabled, waiting, menu, town, craft, siege, screen, selfDisabled);

        public static IEnumerable<object[]> GateRows()
        {
            yield return new object[] { Input(enabled: false), WaitSkipReason.Off };
            yield return new object[] { Input(waiting: false), WaitSkipReason.NotWaiting };
            yield return new object[] { Input(menu: false), WaitSkipReason.NotWaiting };
            yield return new object[] { Input(town: false), WaitSkipReason.NotInTown };
            yield return new object[] { Input(craft: false), WaitSkipReason.CannotCraft };
            yield return new object[] { Input(siege: true), WaitSkipReason.Siege };
            yield return new object[] { Input(screen: true), WaitSkipReason.Screen };
            yield return new object[] { Input(selfDisabled: true), WaitSkipReason.SelfDisabled };
            // fixed order: the first failing gate wins
            yield return new object[] { Input(enabled: false, waiting: false, town: false, craft: false, siege: true, screen: true, selfDisabled: true), WaitSkipReason.Off };
            yield return new object[] { Input(waiting: false, town: false, craft: false, siege: true, screen: true, selfDisabled: true), WaitSkipReason.NotWaiting };
            yield return new object[] { Input(town: false, craft: false, siege: true, screen: true, selfDisabled: true), WaitSkipReason.NotInTown };
            yield return new object[] { Input(craft: false, siege: true, screen: true, selfDisabled: true), WaitSkipReason.CannotCraft };
            yield return new object[] { Input(siege: true, screen: true, selfDisabled: true), WaitSkipReason.Siege };
            yield return new object[] { Input(screen: true, selfDisabled: true), WaitSkipReason.Screen };
        }

        [Theory]
        [MemberData(nameof(GateRows))]
        public void Gate_skips_with_the_first_failing_reason(WaitGateInput input, WaitSkipReason expected)
        {
            WaitGateDecision decision = WaitSmithingGate.Decide(input);

            Assert.False(decision.Run);
            Assert.Equal(expected, decision.Reason);
        }

        [Fact]
        public void Gate_runs_when_everything_holds()
        {
            WaitGateDecision decision = WaitSmithingGate.Decide(Input());

            Assert.True(decision.Run);
            Assert.Equal(WaitSkipReason.None, decision.Reason);
        }

        // ---- fixtures ----

        private static SmithSnapshot Smith(string id, int stamina, int max = 300)
            => new SmithSnapshot(id, id, stamina, max, 10, 6,
                new[] { TestStock.WoodToCharcoal(0, charcoalOut: 3), TestStock.OreToIron1(1), TestStock.Iron1ToIron2(2) },
                hasCuriousSmelter: true, hasPracticalSmelter: true, hasPracticalRefiner: true);

        private static SmithingRunOptions RefineOnly(int charcoalReserve = 5)
            => new SmithingRunOptions(0, SmeltGuardRules.Default, new RefinePolicy(RefineGoal.Balanced, 10, charcoalReserve));

        private static SmithingRunTests.FakeSmithingConnector RefineRig(int stamina = 100)
            => new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("a", stamina) }, new SmeltCandidate[0],
                TestStock.Of((TestStock.Wood, 40), (TestStock.IronOre, 30), (TestStock.Charcoal, 8)));

        private static SmeltCandidate Stack(string key, int count)
            => new SmeltCandidate(key, key, count, false, 10, "tpl", false, key, new[] { 1, 0, 0, 0, 0, 0, 0, 2, -1 }, false, ItemQualityLevel.Common, false);

        // ---- stamina floor ----

        [Fact]
        public void Floor_with_keep_zero_returns_the_inner_snapshots_unchanged()
        {
            var inner = RefineRig();
            var floor = new StaminaFloorConnector(inner, 0);

            IReadOnlyList<SmithSnapshot> smiths = floor.GetSmiths();

            Assert.Equal(100, smiths[0].Stamina);
            Assert.Same(floor.GetSmiths().GetType(), inner.GetSmiths().GetType());
            var stub = new FixedSmiths(new[] { Smith("a", 50) });
            Assert.Same(stub.Smiths, new StaminaFloorConnector(stub, 0).GetSmiths());
            Assert.Same(stub.Smiths, new StaminaFloorConnector(stub, -5).GetSmiths());
        }

        [Fact]
        public void Floor_reduces_stamina_clamps_at_zero_and_keeps_everything_else()
        {
            var stub = new FixedSmiths(new[] { Smith("a", 100, 250), Smith("b", 30) });

            IReadOnlyList<SmithSnapshot> smiths = new StaminaFloorConnector(stub, 40).GetSmiths();

            Assert.Equal(60, smiths[0].Stamina);
            Assert.Equal(250, smiths[0].MaxStamina);
            Assert.Equal(10, smiths[0].SmeltEnergyCost);
            Assert.Equal(6, smiths[0].RefineEnergyCost);
            Assert.Equal(3, smiths[0].RefineFormulas.Count);
            Assert.True(smiths[0].HasCuriousSmelter && smiths[0].HasPracticalSmelter && smiths[0].HasPracticalRefiner);
            Assert.Equal(6, smiths[0].Capacity);
            Assert.Equal(10, smiths[0].RefineCapacity);
            Assert.Equal(0, smiths[1].Stamina);
            Assert.Equal(0, smiths[1].RefineCapacity);
        }

        [Fact]
        public void Floor_delegates_everything_else()
        {
            var inner = RefineRig();
            var floor = new StaminaFloorConnector(inner, 40);

            Assert.True(floor.ExecuteRefine("a", 1));
            Assert.Single(inner.CallLog);
            Assert.Equal(inner.GetMaterialStock().Get(TestStock.IronOre), floor.GetMaterialStock().Get(TestStock.IronOre));
            Assert.Empty(floor.GetSmeltCandidates());
        }

        [Fact]
        public void Floor_planning_leaves_at_least_the_kept_stamina()
        {
            var inner = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("a", 100), Smith("b", 70) }, new[] { Stack("sword", 20) },
                TestStock.Of((TestStock.Wood, 80), (TestStock.IronOre, 60), (TestStock.Charcoal, 20)));
            var floor = new StaminaFloorConnector(inner, 35);
            var options = new SmithingRunOptions(100, SmeltGuardRules.Default, new RefinePolicy(RefineGoal.Balanced, 10, 5));

            RunPreview preview = SmithingRun.Preview(floor, options, new WaitTrace());
            RunOutcome outcome = SmithingRun.Execute(floor, preview, options, new WaitTrace());

            Assert.True(outcome.Executed > 0);
            foreach (SmithSnapshot smith in inner.GetSmiths())
            {
                Assert.True(smith.Stamina >= 35, smith.HeroId + " has " + smith.Stamina);
            }
        }

        [Fact]
        public void Floor_smith_below_the_kept_stamina_plans_nothing()
        {
            var inner = RefineRig(stamina: 30);
            var floor = new StaminaFloorConnector(inner, 40);

            RunPreview preview = SmithingRun.Preview(floor, RefineOnly(), new WaitTrace());
            RunOutcome outcome = SmithingRun.Execute(floor, preview, RefineOnly(), new WaitTrace());

            Assert.Equal(0, outcome.Planned);
            Assert.Empty(inner.CallLog);
        }

        private sealed class FixedSmiths : ISmithingConnector
        {
            public readonly IReadOnlyList<SmithSnapshot> Smiths;

            public FixedSmiths(SmithSnapshot[] smiths)
            {
                Smiths = smiths;
            }

            public IReadOnlyList<SmithSnapshot> GetSmiths() => Smiths;
            public IReadOnlyList<SmeltCandidate> GetSmeltCandidates() => new SmeltCandidate[0];
            public bool ExecuteSmelt(string heroId, string stackKey) => false;
            public MaterialStock GetMaterialStock() => new MaterialStock();
            public bool ExecuteRefine(string heroId, int formulaIndex) => false;
            public void Report(string message, ReportTone tone = ReportTone.Neutral) { }
        }

        // ---- action budget ----

        [Fact]
        public void Budget_smaller_than_the_plan_executes_exactly_the_cap_in_plan_order()
        {
            var full = RefineRig();
            RunPreview fullPreview = SmithingRun.Preview(full, RefineOnly(), new WaitTrace());
            RunOutcome fullOutcome = SmithingRun.Execute(full, fullPreview, RefineOnly(), new WaitTrace());
            Assert.True(fullOutcome.Executed > 5);

            var capped = RefineRig();
            RunPreview preview = SmithingRun.Preview(capped, RefineOnly(), new WaitTrace());
            RunOutcome outcome = SmithingRun.Execute(capped, preview, RefineOnly(), new WaitTrace(), 5);

            Assert.True(outcome.CapReached);
            Assert.Equal(5, capped.CallLog.Count);
            Assert.Equal(full.CallLog.Take(5), capped.CallLog);
            Assert.Equal(5, outcome.Executed);
            Assert.Equal(0, outcome.Refused);
            Assert.True(capped.LowestCharcoalSeen >= 5, "charcoal reserve held: " + capped.LowestCharcoalSeen);
        }

        [Fact]
        public void Budget_larger_than_the_plan_or_zero_matches_the_plain_execute()
        {
            var plain = RefineRig();
            RunOutcome plainOutcome = SmithingRun.Execute(plain, SmithingRun.Preview(plain, RefineOnly(), new WaitTrace()), RefineOnly(), new WaitTrace());

            foreach (int cap in new[] { 0, -1, 10000, plainOutcome.Executed })
            {
                var other = RefineRig();
                RunOutcome outcome = SmithingRun.Execute(other, SmithingRun.Preview(other, RefineOnly(), new WaitTrace()), RefineOnly(), new WaitTrace(), cap);

                Assert.False(outcome.CapReached);
                Assert.Equal(plain.CallLog, other.CallLog);
                Assert.Equal(plainOutcome.Planned, outcome.Planned);
                Assert.Equal(plainOutcome.Executed, outcome.Executed);
            }

            Assert.False(plainOutcome.CapReached);
        }

        [Fact]
        public void Budget_counts_smelts_and_charcoal_refines_and_keeps_floors()
        {
            Func_Rig rig = () => new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("a", 200) }, new[] { Stack("sword", 10) },
                TestStock.Of((TestStock.Wood, 20), (TestStock.Charcoal, 2)));
            var options = new SmithingRunOptions(100, SmeltGuardRules.Default, new RefinePolicy(RefineGoal.Balanced, 10, 1));
            var full = rig();
            SmithingRun.Execute(full, SmithingRun.Preview(full, options, new WaitTrace()), options, new WaitTrace());

            var capped = rig();
            RunOutcome outcome = SmithingRun.Execute(capped, SmithingRun.Preview(capped, options, new WaitTrace()), options, new WaitTrace(), 4);

            Assert.True(outcome.CapReached);
            Assert.Equal(4, capped.CallLog.Count);
            Assert.Equal(full.CallLog.Take(4), capped.CallLog);
            Assert.True(capped.LowestCharcoalSeen >= 0);
        }

        private delegate SmithingRunTests.FakeSmithingConnector Func_Rig();

        // ---- silent trace ----

        [Fact]
        public void WaitTrace_collects_only_counts()
        {
            var rig = new SmithingRunTests.FakeSmithingConnector(
                new[] { Smith("a", 200) }, new[] { Stack("sword", 3) },
                TestStock.Of((TestStock.Wood, 20), (TestStock.IronOre, 10), (TestStock.Charcoal, 6)));
            var options = new SmithingRunOptions(100, SmeltGuardRules.Default, new RefinePolicy(RefineGoal.Balanced, 10, 1));
            var trace = new WaitTrace();

            RunOutcome outcome = SmithingRun.Execute(rig, SmithingRun.Preview(rig, options, trace), options, trace);

            Assert.Equal(outcome.Report.Entries.Sum(e => e.Smelted), trace.Smelted);
            Assert.Equal(outcome.Report.Entries.Sum(e => e.Refined), trace.Refined);
            Assert.True(trace.Smelted > 0 && trace.Refined > 0);
            Assert.NotNull(trace.Report);
            Assert.Equal(outcome.Report.Entries.Count, trace.Report.Entries.Count);
        }

        // ---- summary ----

        [Fact]
        public void Summary_sums_ticks_and_iron_tiers_and_ignores_empty_ticks()
        {
            var summary = new WaitSummary();
            Assert.False(summary.HasContent);

            var rig = RefineRig(stamina: 70);
            MaterialStock start = rig.GetMaterialStock();
            summary.Add(SmithingRun.Execute(rig, SmithingRun.Preview(rig, RefineOnly(), new WaitTrace()), RefineOnly(), new WaitTrace()));
            WaitSummaryData one = summary.Snapshot();
            Assert.True(summary.HasContent);
            Assert.Equal(1, one.Ticks);
            Assert.Equal(10, one.Refined);
            Assert.Equal(0, one.Smelted);
            Assert.Equal(60, one.StaminaSpent);
            MaterialStock end = rig.GetMaterialStock();
            for (int tier = 1; tier <= 6; tier++)
            {
                Assert.Equal(end.Get(tier) - start.Get(tier), one.IronGainByTier[tier - 1]);
            }

            // empty tick (no stamina left) and a stale outcome add nothing
            summary.Add(SmithingRun.Execute(rig, SmithingRun.Preview(rig, RefineOnly(), new WaitTrace()), RefineOnly(), new WaitTrace()));
            summary.Add(RunOutcome.Stale);
            summary.Add(null);
            Assert.Equal(1, summary.Snapshot().Ticks);

            rig = RefineRig(stamina: 40);
            MaterialStock start2 = rig.GetMaterialStock();
            summary.Add(SmithingRun.Execute(rig, SmithingRun.Preview(rig, RefineOnly(), new WaitTrace()), RefineOnly(), new WaitTrace()));
            WaitSummaryData two = summary.Snapshot();
            Assert.Equal(2, two.Ticks);
            Assert.Equal(15, two.Refined);
            Assert.Equal(90, two.StaminaSpent);
            Assert.Equal(6, two.IronGainByTier.Length);

            summary.Clear();
            Assert.False(summary.HasContent);
            Assert.Equal(0, summary.Snapshot().Refined);
            Assert.All(summary.Snapshot().IronGainByTier, g => Assert.Equal(0, g));
        }

        [Fact]
        public void Summary_counts_what_was_executed_when_the_cap_was_reached()
        {
            var rig = RefineRig();
            var summary = new WaitSummary();

            RunOutcome outcome = SmithingRun.Execute(rig, SmithingRun.Preview(rig, RefineOnly(), new WaitTrace()), RefineOnly(), new WaitTrace(), 4);
            summary.Add(outcome);

            Assert.True(outcome.CapReached);
            Assert.Equal(4, summary.Snapshot().Refined);
            Assert.Equal(24, summary.Snapshot().StaminaSpent);
        }

        // ---- fail-safe ----

        [Fact]
        public void FailSafe_disables_on_the_third_consecutive_failure_only()
        {
            var failSafe = new WaitFailSafe();

            Assert.False(failSafe.RecordFailure());
            Assert.False(failSafe.RecordFailure());
            Assert.False(failSafe.IsDisabled);
            Assert.True(failSafe.RecordFailure());
            Assert.True(failSafe.IsDisabled);
            Assert.False(failSafe.RecordFailure());
        }

        [Fact]
        public void FailSafe_success_resets_the_count_and_Reset_reenables()
        {
            var failSafe = new WaitFailSafe();
            failSafe.RecordFailure();
            failSafe.RecordFailure();
            failSafe.RecordSuccess();

            Assert.False(failSafe.RecordFailure());
            Assert.False(failSafe.RecordFailure());
            Assert.False(failSafe.IsDisabled);
            Assert.True(failSafe.RecordFailure());

            failSafe.Reset();
            Assert.False(failSafe.IsDisabled);
            Assert.False(failSafe.RecordFailure());
            Assert.Equal(3, WaitSmithing.MaxConsecutiveFailures);
            Assert.Equal(200, WaitSmithing.MaxActionsPerTick);
        }

        // ---- proof lines ----

        private const string Ts = "08:00:00.000";

        [Fact]
        public void Proof_WAIT_line_has_the_exact_format()
        {
            string line = ProofFormat.WaitTick(Ts, 5, 14, "Epicrotea", WaitScope.RefineOnly, 80, 20, 10, 0,
                TestStock.Of((2, 3), (8, 9)), TestStock.Of((2, 9), (8, 3)), 4, "done");

            Assert.Equal("[08:00:00.000] [PROOF] WAIT day=5 hour=14 settlement=Epicrotea scope=refine stamina=80->20 refined=10 smelted=0 mats=Iron2:3->9,Charcoal:9->3 ms=4 stop=done", line);
        }

        [Fact]
        public void Proof_WAIT_line_scope_smelt_and_no_material_change()
        {
            string line = ProofFormat.WaitTick(Ts, 1, 2, "Pen Cannoc", WaitScope.RefineAndSmelt, 10, 0, 1, 1,
                TestStock.Of((2, 3)), TestStock.Of((2, 3)), 12, "cap");

            Assert.Equal("[08:00:00.000] [PROOF] WAIT day=1 hour=2 settlement=\"Pen Cannoc\" scope=refine+smelt stamina=10->0 refined=1 smelted=1 ms=12 stop=cap", line);
        }

        [Fact]
        public void Proof_WAIT_END_line_has_the_exact_format()
        {
            Assert.Equal("[08:00:00.000] [PROOF] WAIT-END settlement=Epicrotea ticks=8 refined=41 smelted=12 spent=480 skips=off:2,nothing:5",
                ProofFormat.WaitEnd(Ts, "Epicrotea", 8, 41, 12, 480, "off:2,nothing:5"));
        }

        [Theory]
        [InlineData(WaitSkipReason.NotWaiting, true)]
        [InlineData(WaitSkipReason.NotInTown, true)]
        [InlineData(WaitSkipReason.Screen, false)]
        [InlineData(WaitSkipReason.CannotCraft, false)]
        [InlineData(WaitSkipReason.Siege, false)]
        [InlineData(WaitSkipReason.SelfDisabled, false)]
        public void EndsWait_only_for_reasons_that_mean_the_wait_is_over(WaitSkipReason reason, bool ends)
        {
            Assert.Equal(ends, reason.EndsWait());
        }

        [Fact]
        public void WaitTrace_accumulates_performed_actions_silently_over_calls()
        {
            var rig = RefineRig(stamina: 70);
            var trace = new WaitTrace();
            Assert.Equal(0, trace.PerformedRefined);

            RunOutcome outcome = SmithingRun.Execute(rig, SmithingRun.Preview(rig, RefineOnly(), trace), RefineOnly(), trace);

            Assert.Equal(10, trace.PerformedRefined);
            Assert.Equal(0, trace.PerformedSmelted);
            Assert.Equal(60, trace.PerformedStamina);
            Assert.Equal(outcome.Report.Entries.Sum(e => e.Refined), trace.PerformedRefined);

            var log = new ProofActionLog();
            log.Add(Smith("a", 60), false, "Iron 2");
            log.Add(Smith("a", 60), true, "Axe");
            trace.ActionsPerformed(log);
            trace.ActionsPerformed(null);
            Assert.Equal(11, trace.PerformedRefined);
            Assert.Equal(1, trace.PerformedSmelted);
            Assert.Equal(60 + log.StaminaSpent, trace.PerformedStamina);
        }

        [Fact]
        public void Summary_AddCounts_books_work_of_a_failed_tick_without_tiers()
        {
            var summary = new WaitSummary();
            summary.AddCounts(0, 0, 0);
            Assert.False(summary.HasContent);

            summary.AddCounts(3, 1, 24);
            WaitSummaryData data = summary.Snapshot();
            Assert.True(summary.HasContent);
            Assert.Equal(1, data.Ticks);
            Assert.Equal(3, data.Refined);
            Assert.Equal(1, data.Smelted);
            Assert.Equal(24, data.StaminaSpent);
            Assert.All(data.IronGainByTier, g => Assert.Equal(0, g));
        }

        [Fact]
        public void SkipCounter_labels_stale_ticks_separately_after_nothing()
        {
            var counter = new WaitSkipCounter();
            counter.AddStale();
            counter.AddNothing();
            counter.AddStale();

            Assert.Equal("nothing:1,stale:2", counter.Format());
            counter.Clear();
            Assert.Equal("-", counter.Format());
        }

        [Fact]
        public void SkipCounter_formats_in_fixed_order_and_dash_when_empty()
        {
            var counter = new WaitSkipCounter();
            Assert.Equal("-", counter.Format());

            counter.AddNothing();
            counter.Add(WaitSkipReason.Screen);
            counter.Add(WaitSkipReason.Off);
            counter.Add(WaitSkipReason.Screen);
            counter.Add(WaitSkipReason.None);
            counter.AddNothing();

            Assert.Equal("off:1,screen:2,nothing:2", counter.Format());
            counter.Clear();
            Assert.Equal("-", counter.Format());
        }

        [Fact]
        public void Day_line_is_unchanged_without_wait_ticks_and_names_them_with()
        {
            var plain = new DayAccumulator();
            plain.AddRun(3, 2, 40, TestStock.Of((2, 10), (8, 4)), TestStock.Of((2, 12), (8, 3)));
            plain.AddWait(0, 0, 0);
            Assert.Equal("[08:00:00.000] [PROOF] DAY runs=1 smelts=3 refines=2 spent=40 mats=Iron2:+2,Charcoal:-1", plain.Format(Ts));

            var day = new DayAccumulator();
            day.AddWait(10, 0, 60);
            day.AddWait(4, 2, 50);
            Assert.True(day.HasActivity);
            Assert.Equal("[08:00:00.000] [PROOF] DAY wait_ticks=2 wait_refines=14 wait_smelts=2", day.Format(Ts));
            Assert.Null(day.Format(Ts));
        }
    }
}
