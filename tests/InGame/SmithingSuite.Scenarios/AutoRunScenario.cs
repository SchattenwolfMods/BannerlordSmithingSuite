using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-8 (SPEC-SLICE10 AC-A1): the one-click town option "smithingsuite_auto". In a town with a
    /// smeltable maul stack and a second (hammer) stack left out through
    /// <see cref="SmithingSession.ExcludedStacks"/>, the option's condition holds and it is enabled; a
    /// screenshot of the town menu is taken BEFORE the click, then the option's consequence runs
    /// through <c>RunMenuOptionConsequence</c>. Afterwards the maul stack shrank by exactly what the
    /// preview (made right before, same state) planned to smelt, the left-out hammer stack is
    /// untouched, no confirmation was asked, and exactly one summary chat line was displayed (both
    /// captured from <c>InformationManager</c>). The party leaves the town again and the session
    /// store is cleared in the finally block.
    /// </summary>
    public sealed class AutoRunScenario : IScenario
    {
        private const string AutoOptionId = "smithingsuite_auto";
        private const string SecondWeaponItemId = "peasant_hammer_1_t1";
        private const int SecondWeaponCount = 6;

        private readonly List<string> _messages = new List<string>();

        public string Id => "smithing.auto-run";

        // Proof log (SPEC-SLICE11 AC2/AC3): the click leaves UI -> RUN -> SMELT/REFINE -> RUN-END, in that order, and the
        // RUN-END counts and materials are the ones the run really had (preview counts, live stock change).
        private static void CheckProofLog(IScenarioContext ctx, ModLogTail tail, RunPreview preview, MaterialStock before, MaterialStock after)
        {
            List<ProofLine> all = tail.ProofLines();
            int ui = all.FindIndex(l => l.Tag == "UI" && l.Has("button", AutoOptionId));
            int run = all.FindIndex(l => l.Tag == "RUN" && l.Has("source", "menu-auto"));
            int end = all.FindIndex(l => l.Tag == "RUN-END");
            ctx.Check("auto.proof-ui-line", ui >= 0, "the log holds 'UI button=" + AutoOptionId + "' written by the click",
                ModLogTail.Evidence(all.Where(l => l.Tag == "UI"), all.Count));
            ctx.Check("auto.proof-run-line", run > ui && ui >= 0, "a 'RUN source=menu-auto' line after the UI line",
                ModLogTail.Evidence(all.Where(l => l.Tag == "RUN"), all.Count));
            int actions = all.Count(l => (l.Tag == "SMELT" || l.Tag == "REFINE"));
            bool actionsBetween = run >= 0 && end > run && all.Skip(run).Take(end - run).Any(l => l.Tag == "SMELT" || l.Tag == "REFINE");
            ctx.Check("auto.proof-actions", actionsBetween, "at least one SMELT or REFINE line between RUN and RUN-END",
                actions + " SMELT/REFINE lines in total, RUN at " + run + ", RUN-END at " + end);

            int smelts;
            int refines;
            ModLogTail.ExpectedCounts(preview, out smelts, out refines);
            ProofLine endLine = end >= 0 ? all[end] : null;
            string counts = endLine == null ? "no RUN-END line (" + all.Count + " proof lines appended)"
                : "smelted=" + endLine.Field("smelted") + " refined=" + endLine.Field("refined");
            ctx.Check("auto.proof-run-end-counts", endLine != null && end > run && endLine.Has("smelted", smelts.ToString()) && endLine.Has("refined", refines.ToString()),
                "RUN-END smelted=" + smelts + " refined=" + refines + " (the preview's counts)", counts);

            string diff = endLine == null ? "no RUN-END line" : ModLogTail.MaterialsDiff(endLine.Field("mats"), before, after);
            ctx.Check("auto.proof-run-end-mats", diff == null, "RUN-END mats lists exactly the materials whose stock changed, before->after",
                diff ?? "equal (" + endLine.Field("mats") + ")");
        }

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            System.Action<InformationMessage> capture = message => _messages.Add(message.Information);
            int inquiries = 0;
            System.Action<InquiryData, bool, bool> onInquiry = (data, pause, prioritize) => inquiries++;
            bool subscribed = false;
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                ItemObject second = MBObjectManager.Instance.GetObject<ItemObject>(SecondWeaponItemId);
                bool secondOk = second != null && second.WeaponDesign != null
                    && !SmeltScenarioSupport.GetLockedKeys().Contains(SmeltScenarioSupport.LockKey(second, null));
                ctx.Check("auto.second-weapon", secondOk, SecondWeaponItemId + " exists with a WeaponDesign and is not locked", secondOk ? "ok" : "unusable");
                if (!secondOk)
                {
                    yield break;
                }

                Settlement town = TownFixture.FindTown(TownFixture.IsAtPeaceWithPlayer);
                if (town == null)
                {
                    throw new System.InvalidOperationException("no town that is not besieged, has no map event and is not at war with the player");
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                fixture.AddInputs();
                fixture.Roster.AddToCounts(second, SecondWeaponCount);
                fixture.Roster.AddToCounts(DefaultItems.HardWood, 2 * SecondWeaponCount);
                yield return ScenarioStep.Ticks(1);

                // Leave the hammer stack out, as the window would.
                var connector = new SmithingConnector();
                string hammerKey = connector.GetSmeltCandidates().Where(c => c.ItemId == second.StringId).Select(c => c.StackKey).FirstOrDefault();
                string maulKey = connector.GetSmeltCandidates().Where(c => c.ItemId == fixture.Weapon.StringId).Select(c => c.StackKey).FirstOrDefault();
                ctx.Check("auto.stack-keys", hammerKey != null && maulKey != null, "both weapon stacks are smeltable candidates",
                    "maul " + (maulKey ?? "none") + ", hammer " + (hammerKey ?? "none"));
                if (hammerKey == null || maulKey == null)
                {
                    yield break;
                }

                SmithingSession.ExcludedStacks.Add(hammerKey);

                // What the click must do: the plan made now, on the state the click will read.
                RunPreview preview = SmithingRun.Preview(connector, SmithingBehavior.CreateRunOptions(), new SmithingLogTrace(), SmithingSession.ExcludedStacks);
                int plannedMaulSmelts = preview.Smelt.Actions.Concat(preview.Rest.Actions).Count(a => a.StackKey == maulKey);
                int plannedHammerSmelts = preview.Smelt.Actions.Concat(preview.Rest.Actions).Count(a => a.StackKey == hammerKey);
                ctx.Check("auto.preview", plannedMaulSmelts > 0 && plannedHammerSmelts == 0,
                    "the preview smelts the maul stack and nothing of the left-out hammer stack",
                    plannedMaulSmelts + " maul smelts, " + plannedHammerSmelts + " hammer smelts planned");
                if (plannedMaulSmelts == 0)
                {
                    yield break;
                }

                int maulBefore = fixture.Roster.GetItemNumber(fixture.Weapon);
                int hammerBefore = fixture.Roster.GetItemNumber(second);
                int ironBefore = fixture.Roster.GetItemNumber(DefaultItems.IronOre);
                MaterialStock stockBefore = connector.GetMaterialStock();

                // Rig bug (2026-12-15): the first shot of a run still shows the loading screen, so take
                // a throwaway shot first. Remove once the rig fixes it.
                foreach (ScenarioStep step in ctx.Screenshot("warmup"))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(5);
                var context = Campaign.Current.CurrentMenuContext;
                GameMenu menu = context == null ? null : context.GameMenu;
                bool inTown = menu != null && menu.StringId == "town";
                ctx.Check("auto.town-menu", inTown, "current menu is 'town'", menu == null ? "no menu" : menu.StringId);
                if (!inTown)
                {
                    yield break;
                }

                int index = -1;
                for (int i = 0; i < menu.MenuItemAmount; i++)
                {
                    if (menu.GetMenuOptionIdString(i) == AutoOptionId)
                    {
                        index = i;
                        break;
                    }
                }

                ctx.Check("auto.option-present", index >= 0, "town menu has option '" + AutoOptionId + "'", index >= 0 ? "index " + index : "missing");
                if (index < 0)
                {
                    yield break;
                }

                bool holds = menu.GetMenuOptionConditionsHold(Game.Current, context, index);
                bool enabled = menu.GetGameMenuOption(index).IsEnabled;
                ctx.Check("auto.option-condition", holds && enabled, "option condition holds and the option is enabled",
                    "condition " + holds + ", enabled " + enabled);
                if (!(holds && enabled))
                {
                    yield break;
                }

                foreach (ScenarioStep step in ctx.Screenshot("town-menu"))
                {
                    yield return step;
                }

                InformationManager.DisplayMessageInternal += capture;
                InformationManager.OnShowInquiry += onInquiry;
                subscribed = true;
                // Only what the click writes counts: mark the log length right before it.
                ModLogTail logTail = ModLogTail.Begin();
                menu.RunMenuOptionConsequence(context, index);
                yield return ScenarioStep.Ticks(2);
                CheckProofLog(ctx, logTail, preview, stockBefore, new SmithingConnector().GetMaterialStock());

                int maulAfter = fixture.Roster.GetItemNumber(fixture.Weapon);
                int hammerAfter = fixture.Roster.GetItemNumber(second);
                int ironAfter = fixture.Roster.GetItemNumber(DefaultItems.IronOre);
                ctx.Check("auto.roster-as-predicted", maulAfter == maulBefore - plannedMaulSmelts,
                    "the maul stack shrank by the " + plannedMaulSmelts + " smelts the preview planned", maulBefore + " -> " + maulAfter);
                System.Collections.Generic.List<string> diffs = OverviewStaleScenario.StockDiffs(preview);
                ctx.Check("auto.stock-as-predicted", diffs.Count == 0, "the whole 9-material party stock after the run equals the preview's predicted stock",
                    diffs.Count == 0 ? "equal (iron ore " + ironBefore + " -> " + ironAfter + ")" : string.Join("; ", diffs));
                ctx.Check("auto.left-out-kept", hammerAfter == hammerBefore, "the left-out hammer stack is still in the roster, unchanged",
                    hammerBefore + " -> " + hammerAfter);

                ctx.Check("auto.no-confirmation", inquiries == 0, "the town option runs without asking", inquiries + " inquiries shown");

                // One line for the whole run, written out here: no line per smith and no detail list.
                int plannedSmelts;
                int plannedRefines;
                ModLogTail.ExpectedCounts(preview, out plannedSmelts, out plannedRefines);
                string work = string.Join(" and ", new[]
                {
                    plannedRefines > 0 ? "refined " + plannedRefines + (plannedRefines > 1 ? " times" : " time") : null,
                    plannedSmelts > 0 ? "smelted " + plannedSmelts + (plannedSmelts > 1 ? " weapons" : " weapon") : null
                }.Where(part => part != null));
                string prefix = "Your smiths " + work + ", spending ";
                List<string> runLines = _messages.Where(m => m.Contains("smelted ") || m.Contains("refined ") || m.Contains("Details:")).ToList();
                ctx.Check("auto.summary-message",
                    runLines.Count == 1 && runLines[0].StartsWith(prefix) && runLines[0].EndsWith(" stamina.") && !runLines[0].Contains("Details:"),
                    "one chat line '" + prefix + "N stamina.'",
                    _messages.Count == 0 ? "no message" : string.Join(" | ", _messages));

                foreach (ScenarioStep step in ctx.Screenshot("auto-run"))
                {
                    yield return step;
                }
            }
            finally
            {
                if (subscribed)
                {
                    InformationManager.DisplayMessageInternal -= capture;
                    InformationManager.OnShowInquiry -= onInquiry;
                }

                SmithingSession.Reset();
                fixture.Restore(ctx);
                TownFixture.LeaveTownNow();
            }
        }
    }
}
