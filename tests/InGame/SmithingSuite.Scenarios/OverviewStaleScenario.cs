using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-6b (AC13, AC12): the plan-then-execute split of the overview window, without the window.
    /// A preview is taken, the inventory changes (one more weapon of the planned smelt), then
    /// Execute must report stale and touch nothing (no action, roster and stamina identical).
    /// A fresh preview must then execute for real, the executed action sequence must equal the
    /// previewed one (charcoal refines, smelts, refines, rest charcoal refines, rest smelts) and
    /// the live 9-material stock afterwards must equal the preview's simulated "after" stock.
    /// </summary>
    public sealed class OverviewStaleScenario : IScenario
    {
        public string Id => "smithing.overview-stale";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                fixture.AddInputs();
                yield return ScenarioStep.Ticks(1);

                var connector = new RecordingConnector(fixture.Roster, fixture.SmithingModel);
                RunPreview preview = Preview(connector);

                // The scenario must be able to fail: a stale check on an empty plan would be vacuous.
                bool hasSmelt = preview.Smelt.Actions.Count > 0;
                ctx.Check("setup.plan-non-empty", !preview.IsEmpty && hasSmelt, "preview has planned actions incl. a smelt",
                    "empty " + preview.IsEmpty + ", smelts " + preview.Smelt.Actions.Count);
                ctx.Check("setup.preview-executes-nothing", connector.Actions.Count == 0, "Preview executed 0 actions", connector.Actions.Count.ToString());
                if (preview.IsEmpty || !hasSmelt)
                {
                    yield break;
                }

                ItemObject smelted = MBObjectManager.Instance.GetObject<ItemObject>(preview.Smelt.Actions[0].ItemId);
                ctx.Check("setup.smelted-item", smelted != null, "planned smelt item " + preview.Smelt.Actions[0].ItemId + " resolves", smelted == null ? "null" : "ok");
                if (smelted == null)
                {
                    yield break;
                }

                // Change the inventory between Preview and Execute.
                fixture.Roster.AddToCounts(smelted, 1);
                yield return ScenarioStep.Ticks(1);
                string beforeStale = fixture.Snapshot();

                RunOutcome stale = Execute(connector, preview);
                ctx.Check("stale.is-stale", stale.IsStale, "Execute on the outdated preview reports IsStale", "IsStale " + stale.IsStale);
                ctx.Check("stale.no-actions", connector.Actions.Count == 0, "0 connector actions executed", connector.Actions.Count.ToString());
                string afterStale = fixture.Snapshot();
                ctx.Check("stale.state-unchanged", afterStale == beforeStale, "roster and stamina identical before/after the stale Execute",
                    afterStale == beforeStale ? "identical" : "before " + beforeStale + " / after " + afterStale);

                // A fresh preview executes for real.
                RunPreview fresh = Preview(connector);

                List<string> planned = PlannedSequence(fresh);
                ctx.Check("fresh.plan-non-empty", planned.Count > 0, "fresh preview has planned actions", planned.Count.ToString());
                if (planned.Count == 0)
                {
                    yield break;
                }

                RunOutcome done = Execute(connector, fresh);
                ctx.Check("fresh.not-stale", !done.IsStale, "Execute on the fresh preview is not stale", "IsStale " + done.IsStale);
                ctx.Check("fresh.actions", connector.Actions.Count > 0, "> 0 connector actions executed", connector.Actions.Count.ToString());

                List<string> executed = connector.Actions.Select(Describe).ToList();
                foreach (string line in executed)
                {
                    ctx.Log(line);
                }

                ctx.Check("ac12.sequence", executed.SequenceEqual(planned),
                    "executed sequence == planned sequence (" + planned.Count + " actions)",
                    executed.Count + " executed" + (executed.SequenceEqual(planned) ? "" : "; first difference at " + FirstDifference(planned, executed)));
                ctx.Check("ac12.all-succeeded", connector.Actions.All(a => a.Succeeded), "every executed action succeeded",
                    connector.Actions.Count(a => !a.Succeeded) + " refused");

                List<string> diffs = StockDiffs(fresh);
                ctx.Check("ac12.stock-after", diffs.Count == 0, "live 9-material stock == preview.After.Stock",
                    diffs.Count == 0 ? "equal" : string.Join("; ", diffs));
            }
            finally
            {
                fixture.Restore(ctx);
            }
        }

        // The same call the window's Preview makes (SmithyOverviewVM.Replan), without the window.
        internal static RunPreview Preview(ISmithingConnector connector, IEnumerable<string> excludedStacks = null)
        {
            SmithingLog.BeginRun("TestRig");
            try
            {
                return SmithingRun.Preview(connector, SmithingBehavior.CreateRunOptions(), new SmithingLogTrace(), excludedStacks);
            }
            finally
            {
                SmithingLog.EndRun();
            }
        }

        /// <summary>Material ordinals whose live stock differs from the preview's simulated "after" stock.</summary>
        internal static List<string> StockDiffs(RunPreview preview)
        {
            MaterialStock live = new SmithingConnector().GetMaterialStock();
            var diffs = new List<string>();
            for (int material = 0; material < SmeltScenarioSupport.CraftingMaterialCount; material++)
            {
                if (live.Get(material) != preview.After.Stock.Get(material))
                {
                    diffs.Add("[" + material + "] live " + live.Get(material) + " vs simulated " + preview.After.Stock.Get(material));
                }
            }

            return diffs;
        }

        // The same call the window's Execute button makes (SmithyOverviewVM.ExecuteRun).
        internal static RunOutcome Execute(ISmithingConnector connector, RunPreview preview)
        {
            SmithingLog.BeginRun("TestRig");
            try
            {
                return SmithingRun.Execute(connector, preview, SmithingBehavior.CreateRunOptions(), new SmithingLogTrace());
            }
            finally
            {
                SmithingLog.EndRun();
            }
        }

        // Replay order of SmithingRun.Replay: smelt-phase charcoal refines, smelts, refines, rest-phase charcoal refines, rest smelts.
        internal static List<string> PlannedSequence(RunPreview preview)
        {
            var sequence = new List<string>();
            AddPhase(sequence, preview.Smelt);
            foreach (RefineAction action in preview.Refine.Actions)
            {
                sequence.Add(RefineText(action));
            }

            AddPhase(sequence, preview.Rest);
            return sequence;
        }

        private static void AddPhase(List<string> sequence, SmeltPlan plan)
        {
            foreach (RefineAction action in plan.CharcoalActions)
            {
                sequence.Add(RefineText(action));
            }

            foreach (SmeltAction action in plan.Actions)
            {
                sequence.Add("smelt " + action.HeroId + " -> " + action.StackKey);
            }
        }

        private static string RefineText(RefineAction action)
        {
            return "refine " + action.HeroId + " -> [" + action.FormulaIndex + "]";
        }

        internal static string Describe(ObservedAction action)
        {
            return (action.IsSmelt ? "smelt " : "refine ") + action.HeroId + " -> " + action.Target;
        }

        internal static string FirstDifference(List<string> planned, List<string> executed)
        {
            for (int i = 0; i < System.Math.Max(planned.Count, executed.Count); i++)
            {
                string p = i < planned.Count ? planned[i] : "(none)";
                string e = i < executed.Count ? executed[i] : "(none)";
                if (p != e)
                {
                    return "#" + i + " planned '" + p + "' executed '" + e + "'";
                }
            }

            return "none";
        }
    }
}
