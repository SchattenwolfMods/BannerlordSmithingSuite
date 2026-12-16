using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>The proof data a run hands out: folded SMELT/REFINE groups and the material before/after.</summary>
    public class ProofRunTraceTests
    {
        private sealed class CapturingTrace : SmithingRunTests.NoOpTrace
        {
            public readonly List<string> Lines = new List<string>();

            public override void ActionsPerformed(ProofActionLog actions)
            {
                Lines.AddRange(actions.Format("00:00:00.000"));
            }
        }

        [Fact]
        public void Execute_reports_one_folded_smelt_line_per_smith_and_item_with_stamina_before_and_after()
        {
            var smith = new SmithSnapshot("hero-1", "Arya", 100, 100, 10, 0, null);
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { smith },
                new[] { new SmeltCandidate("sword", "Iron Sword", 3, false) },
                TestStock.AmpleCharcoal());
            var trace = new CapturingTrace();

            RunPreview preview = SmithingRun.Preview(connector, new SmithingRunOptions(100, SmeltGuardRules.Default), trace);
            RunOutcome outcome = SmithingRun.Execute(connector, preview, trace);

            Assert.Equal(new[] { "[00:00:00.000] [PROOF] SMELT hero=Arya item=\"Iron Sword\" x=3 stamina=100->70" }, trace.Lines.ToArray());
            Assert.Equal(3, outcome.Executed);
        }

        [Fact]
        public void Execute_hands_out_the_material_stock_before_and_after_when_something_ran()
        {
            var smith = new SmithSnapshot("hero-1", "Arya", 100, 100, 10, 0, null);
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { smith },
                new[] { new SmeltCandidate("sword", "Iron Sword", 1, false) },
                TestStock.Of((TestStock.Charcoal, 5)));

            RunOutcome outcome = SmithingRun.Execute(
                connector, SmithingRun.Preview(connector, new SmithingRunOptions(100, SmeltGuardRules.Default), new SmithingRunTests.NoOpTrace()),
                new SmithingRunTests.NoOpTrace());

            Assert.Equal(5, outcome.MaterialsBefore.Get(TestStock.Charcoal));
            Assert.Equal(4, outcome.MaterialsAfter.Get(TestStock.Charcoal));
        }

        [Fact]
        public void Execute_without_anything_to_do_logs_no_actions_and_hands_out_no_materials()
        {
            var smith = new SmithSnapshot("hero-1", "Arya", 100, 100, 10, 0, null);
            var connector = new SmithingRunTests.FakeSmithingConnector(new[] { smith }, new SmeltCandidate[0]);
            var trace = new CapturingTrace();

            RunOutcome outcome = SmithingRun.Execute(
                connector, SmithingRun.Preview(connector, new SmithingRunOptions(100, SmeltGuardRules.Default), trace), trace);

            Assert.Empty(trace.Lines);
            Assert.Null(outcome.MaterialsAfter);
            Assert.True(outcome.Report.NothingHappened);
        }

        [Fact]
        public void Execute_that_throws_mid_run_still_hands_out_the_actions_performed_before_the_failure()
        {
            var smith = new SmithSnapshot("hero-1", "Arya", 100, 100, 10, 0, null);
            var connector = new SmithingRunTests.FakeSmithingConnector(
                new[] { smith },
                new[] { new SmeltCandidate("sword", "Iron Sword", 3, false) },
                TestStock.AmpleCharcoal(),
                smeltShouldSucceed: (hero, stack, call) =>
                {
                    if (call == 3)
                    {
                        throw new System.InvalidOperationException("engine failure");
                    }

                    return true;
                });
            var trace = new CapturingTrace();
            RunPreview preview = SmithingRun.Preview(connector, new SmithingRunOptions(100, SmeltGuardRules.Default), trace);

            Assert.Throws<System.InvalidOperationException>(() => SmithingRun.Execute(connector, preview, trace));

            Assert.Equal(new[] { "[00:00:00.000] [PROOF] SMELT hero=Arya item=\"Iron Sword\" x=2 stamina=100->80" }, trace.Lines.ToArray());
        }
    }
}
