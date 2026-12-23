using System;
using Helpers;
using SmithingSuite.Logic;
using SmithingSuite.UI;
using SmithingSuite.UI.Overview;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// Owns the one Smithing Suite town menu option, "Smelt and refine automatically": a one-click
    /// run of the same plan the Smithy overview window shows (the window itself opens from the
    /// crafting screen, SPEC-SLICE10). Mirrors the AutoTrader's town-menu pattern, but registers on <see cref="CampaignEvents.OnAfterSessionLaunchedEvent"/>
    /// so the vanilla "town" menu is complete before the option is placed after "town_smithy";
    /// gates the option through <see cref="SettlementAccessModel"/>. Contains no smelt/refine
    /// orchestration or TaleWorlds smithing logic - that lives in the connector and the
    /// engine-free planner/orchestration layer (<see cref="SmithingRun"/>); the window's view
    /// model and the town option plan and execute through it. Also holds the shared helpers the window and the
    /// test-rig scenarios use (<see cref="CreateRunOptions"/>, <see cref="HeroSummaryMessage"/>).
    ///
    /// Diagnostics: every run also writes a detailed trace via <see cref="SmithingLogTrace"/> (an
    /// <see cref="ISmithingTrace"/> implementation backed by <see cref="SmithingLog"/>) so a
    /// tester can verify every acceptance criterion without attaching a debugger. Per-action
    /// execution detail (success/failure and why) is logged by <see cref="SmithingConnector"/>
    /// itself, since it is the only layer that knows the reason a specific action failed.
    /// </summary>
    public class SmithingBehavior : CampaignBehaviorBase
    {
        private readonly ISmithingConnector _connector;
        private readonly ISmithingTrace _trace = new SmithingLogTrace();
        private bool _uiExtenderNoticeShown;

        public SmithingBehavior(ISmithingConnector connector)
        {
            _connector = connector;
        }

        public override void RegisterEvents()
        {
            // OnAfterSessionLaunched, not OnSessionLaunched: MbEvent invokes listeners in REVERSE
            // registration order (AddNonSerializedListener prepends), and mod behaviors register
            // after SandBoxManager.Initialize's vanilla ones. On OnSessionLaunched this listener
            // therefore ran BEFORE PlayerTownVisitCampaignBehavior built the "town" menu, found no
            // "town_smithy" anchor and appended to an empty menu (verified by decompiling
            // MbEvent<T>, SandBoxManager.Initialize and Campaign.OnSessionStart, which raises
            // OnAfterSessionLaunched only once every OnSessionLaunched listener has returned).
            CampaignEvents.OnAfterSessionLaunchedEvent.AddNonSerializedListener(this, OnGameLoaded);
        }

        public override void SyncData(IDataStore dataStore)
        {
            // Slice 1 persists nothing: the plan is recomputed fresh from live state every time
            // the option is triggered.
        }

        private void OnGameLoaded(CampaignGameStarter campaignGameStarter)
        {
            // Bridged once here too (code review Slice 6 finding A): this is the only listener
            // guaranteed to run at the start of every session, so a fresh session starts with the
            // player's saved MCM settings even if the player never opens the town menu that
            // session before some other path (travel stamina, the crafting-screen advisor) reads
            // SmithingSuiteConfig/ScoreWeights. Safe no-op if MCM has not registered the page yet.
            SmithingSuiteMcmSettings.Apply();

            // Left-out stacks live for one campaign session only (SPEC-SLICE10 E1).
            SmithingSession.Reset();

            if (campaignGameStarter == null)
            {
                return;
            }

            // Position resolved by lookup, never an absolute index: on OnAfterSessionLaunched every
            // OnSessionLaunched menu builder (PlayerTownVisitCampaignBehavior's ~13 options, other
            // mods' inserts) has already run, and AddOption is a raw list insert - an absolute index
            // (the old "4") drifts the moment anyone's registration order changes. Anchored on vanilla's own "town_smithy"
            // ("Enter smithy") option (verified by decompiling PlayerTownVisitCampaignBehavior) so
            // ours lands directly after it; falls back to -1 (append before Leave) if that anchor
            // cannot be found. Text is passed RAW (with the "{=id}" marker), never .ToString()'d -
            // CampaignGameStarter.AddGameMenuOption wraps it in its own TextObject internally, and a
            // pre-resolved string would freeze the language at registration time.
            // The only option of the mod: one-click "Smelt and refine automatically" (SPEC-SLICE10 E1),
            // gated by the Craft access check. Players plan in the Smithy overview window instead.
            int index = FindIndexAfterOption(campaignGameStarter, "town", "town_smithy");
            campaignGameStarter.AddGameMenuOption("town", "smithingsuite_auto",
                "{=SmithingSuite_Auto_MenuOption}Smelt and refine automatically",
                new GameMenuOption.OnConditionDelegate(SmithingTownCondition),
                new GameMenuOption.OnConsequenceDelegate(AutoTownConsequence), false, index, false);

            // After the registration: a failing notice must not cost the town option.
            ShowUiExtenderNotice();
        }

        // R-C3/R-W7: without UIExtenderEx the window and the advisor are off; say so once per
        // session as one chat line. The bridge only stores the failure flag.
        private void ShowUiExtenderNotice()
        {
            try
            {
                string notice = UiExtenderNotice.Select(UiExtensionBridge.RegistrationFailed, _uiExtenderNoticeShown);
                if (notice == null)
                {
                    return;
                }

                _uiExtenderNoticeShown = true;
                _connector.Report(new TextObject("{=SmithingSuite_UiExtenderUnavailable}" + notice, null).ToString());
            }
            catch (Exception ex)
            {
                SmithingLog.Error("SmithingBehavior: could not show the UIExtenderEx notice - " + ex);
            }
        }

        /// <summary>
        /// Opens the Smithy overview window on top of the current screen (the crafting screen's button
        /// calls this, SPEC-SLICE10 R-W4). <paramref name="onClosed"/> runs after the window closed, with whether a run happened in it. A failure
        /// is logged and shown as one chat line; it never escapes to the caller.
        /// </summary>
        public void OpenOverview(Action<bool> onClosed)
        {
            try
            {
                string settlementName = Settlement.CurrentSettlement != null && Settlement.CurrentSettlement.Name != null
                    ? Settlement.CurrentSettlement.Name.ToString()
                    : "?";
                SmithyOverviewScreen.Open(_connector, _trace, settlementName, onClosed);
            }
            catch (Exception ex)
            {
                SmithingLog.Error("OpenOverview: could not open the overview - " + ex);
                SmithyOverviewScreen.CloseIfOpen();
                _connector.Report(RunFailedMessage());
            }
        }

        // One click, no window and no popup (SPEC-SLICE10 E1): plans with the session's left-out stacks,
        // replays that plan, reports per smith. The window is the confirm path; the hint on the option
        // says what a click does.
        private void AutoTownConsequence(MenuCallbackArgs args)
        {
            // For the proof log's RUN-END line, written in the finally block.
            RunPreview preview = null;
            RunOutcome outcome = null;
            string proofNote = null;
            bool failed = false;
            bool allLeftOut = false;
            // The click itself; the RUN line that follows carries the content.
            ProofLog.Event("UI", "button", "smithingsuite_auto");
            try
            {
                // Bridged on each use rather than cached: a value the player changes in MCM
                // mid-session must take effect on the very next run (SPEC-SLICE6.md AC10). Inside the
                // try/finally so a bridging exception cannot escape the menu callback and the
                // trace is still flushed by EndRun.
                SmithingSuiteMcmSettings.Apply();

                string settlementName = Settlement.CurrentSettlement != null && Settlement.CurrentSettlement.Name != null
                    ? Settlement.CurrentSettlement.Name.ToString()
                    : "?";
                SmithingLog.BeginRun(settlementName);

                SmithingRunOptions options = CreateRunOptions();
                preview = SmithingRun.Preview(_connector, options, _trace, SmithingSession.ExcludedStacks);
                ProofLog.RunStart("menu-auto", settlementName, preview);
                // Same rule as the window: a stack that is gone cannot stay left out (a stale key matches no candidate, so the plan is unaffected).
                SmithingSession.PruneExcluded(preview.Before.Candidates);
                outcome = SmithingRun.Execute(_connector, preview, options, _trace);

                if (outcome.IsStale)
                {
                    // Cannot happen between two reads in one frame unless the settings changed under us.
                    SmithingLog.Error("AutoTownConsequence: the plan went stale while it was executed");
                    proofNote = RunFailedMessage();
                    _connector.Report(proofNote);
                    return;
                }

                if (outcome.Report.NothingHappened)
                {
                    // Planned work the game refused is not "nothing to do" - say so, or the player
                    // would be told they lack stamina/materials when they do not.
                    // The left-out line only when it is the real reason: every open smelt candidate is left out.
                    int leftOut = SmithingSession.ExcludedStacks.Count;
                    allLeftOut = leftOut > 0 && PlanGapAnalyzer.AllOpenStacksLeftOut(preview, SmithingSession.ExcludedStacks);
                    proofNote = outcome.Report.RefusedActions > 0 ? ActionsRefusedMessage()
                        : allLeftOut ? NothingToDoLeftOutMessage(leftOut) : NothingToDoMessage();
                    _connector.Report(proofNote);
                    return;
                }

                ReportHeroSummaries(_connector, outcome.Report, true);

                // Part of the plan was refused: the same line the window shows.
                if (outcome.Refused > 0)
                {
                    _connector.Report(OverviewTextRenderer.StatusRefused(outcome.Refused));
                }
            }
            catch (Exception ex)
            {
                // A menu callback must not let an exception escape into a crash dialog: log the
                // detail, then tell the player honestly that the run failed.
                SmithingLog.Error("AutoTownConsequence: run failed with an unexpected exception - " + ex);
                failed = true;
                proofNote = RunFailedMessage();
                _connector.Report(proofNote);
            }
            finally
            {
                if (preview != null)
                {
                    // A null outcome here means Execute threw: RUN-END says aborted and measures the party's stock.
                    ProofLog.RunEnd(outcome, ProofFormat.RunEndReason(outcome, failed, allLeftOut), proofNote, _connector);
                }

                // Flushes this run's buffered trace exactly once, also on the early returns above.
                SmithingLog.EndRun();
            }
        }

        // Returns the position directly after the option whose IdString is anchorOptionId, or -1
        // if no such option exists in the menu yet (caller then appends before Leave, same as
        // vanilla's own -1 convention - see AddGameMenuOption). GetPresumedGameMenu and
        // GameMenu.MenuOptions are both public TaleWorlds API (verified by decompiling
        // CampaignGameStarter/GameMenu), so this needs no reflection.
        private static int FindIndexAfterOption(CampaignGameStarter campaignGameStarter, string menuId, string anchorOptionId)
        {
            // Guarded rather than trusted: this runs inside the OnAfterSessionLaunched listener, so an
            // escaping NullReferenceException would break session launch itself, not merely this
            // one menu option.
            GameMenu menu = campaignGameStarter.GetPresumedGameMenu(menuId);
            if (menu != null)
            {
                int position = 0;
                foreach (GameMenuOption option in menu.MenuOptions)
                {
                    if (option.IdString == anchorOptionId)
                    {
                        return position + 1;
                    }

                    position++;
                }
            }

            // Falling back is safe but it silently moves the option, and the placement is the one
            // thing about this feature a player notices before using it. Say which path was taken
            // so a "why is it in the wrong place" report is answerable from the log alone. Flushed
            // because no run is open yet at session launch.
            if (SmithingLog.IsVerbose)
            {
                SmithingLog.Line("SmithingBehavior: menu anchor '" + anchorOptionId + "' not found in menu '"
                    + menuId + "' - appending the option instead of placing it after the anchor");
                SmithingLog.Flush();
            }

            return -1;
        }

        // Craft (not Trade) is the settlement action that actually gates smithy access - it is
        // disabled, for example, while a town is under siege, matching what the smithing menu
        // itself requires.
        private bool SmithingTownCondition(MenuCallbackArgs args)
        {
            bool shouldBeDisabled;
            TextObject disabledText;
            bool canPlayerDo = Campaign.Current.Models.SettlementAccessModel.CanMainHeroDoSettlementAction(
                Settlement.CurrentSettlement, SettlementAccessModel.SettlementAction.Craft,
                out shouldBeDisabled, out disabledText);
            args.optionLeaveType = GameMenuOption.LeaveType.Craft;

            SmithyAccessDecision decision = SmithyAccess.Decide(Settlement.CurrentSettlement != null, canPlayerDo,
                shouldBeDisabled, disabledText == null ? null : disabledText.ToString());
            if (decision.Kind == SmithyAccessKind.NoSettlement)
            {
                return false;
            }

            bool shown = MenuHelper.SetOptionProperties(args, decision.Kind == SmithyAccessKind.Allowed, shouldBeDisabled, disabledText);

            // The hint only while the option is enabled; a disabled option keeps the vanilla reason text.
            if (shown && decision.Kind == SmithyAccessKind.Allowed && args.IsEnabled)
            {
                args.Tooltip = new TextObject(
                    "{=SmithingSuite_Auto_MenuHint}Smelts and refines with every smith in your party right now, using the same plan as the Smithy overview. " +
                    "Weapons you left out there are kept. Open the overview from the crafting screen.", null);
            }

            return shown;
        }

        // One green line per smith that worked; shared by the window's run and the town option.
        // The town option has no window to show the details, so its last line points to the overview (PRINZIPIEN 8).
        internal static void ReportHeroSummaries(ISmithingConnector connector, RunReport report, bool pointToOverview = false)
        {
            for (int i = 0; i < report.Entries.Count; i++)
            {
                string message = HeroSummaryMessage(report.Entries[i]);
                if (pointToOverview && i == report.Entries.Count - 1)
                {
                    message += " " + new TextObject(
                        "{=SmithingSuite_HeroSummaryDetails}Details: Smithy overview in the smithy.", null).ToString();
                }

                connector.Report(message, ReportTone.Positive);
            }
        }

        // One green, full-sentence message PER HERO (vanilla's own convention for a positive
        // completion - see e.g. trade/recruit outcomes), instead of one \n-packed block with a
        // header - vanilla never builds a message that way. Stamina spent is derived from a
        // before/after snapshot pair spanning BOTH phases, not from the planned smelt/refine cost -
        // see RunReport.From, which computed staminaSpent for each entry the same way.
        internal static string HeroSummaryMessage(RunReportEntry entry)
        {
            return new TextObject(
                    "{=SmithingSuite_HeroSummary}{HERO} smelted {SMELTED} {?(SMELTED > 1)}items{?}item{\\?} and " +
                    "refined {REFINED} {?(REFINED > 1)}items{?}item{\\?}, spending {STAMINA} stamina.",
                    null)
                .SetTextVariable("HERO", entry.HeroName)
                .SetTextVariable("SMELTED", entry.Smelted)
                .SetTextVariable("REFINED", entry.Refined)
                .SetTextVariable("STAMINA", entry.StaminaSpent)
                .ToString();
        }

        /// <summary>
        /// Builds the run options from <see cref="SmithingSuiteConfig"/>. Here, not inside
        /// SmithingRun, because SmithingRun is engine-free and must not reference the config (see
        /// SmithingRun.Execute's doc). Public so the test-rig scenarios run with exactly the options
        /// the menu run uses, including the MCM -> config bridging of the smelt guards.
        /// </summary>
        public static SmithingRunOptions CreateRunOptions()
        {
            return new SmithingRunOptions(
                SmithingSuiteConfig.SmeltStaminaSharePercent,
                CreateGuardRules(SmithingSuiteConfig.MaxSmeltValue),
                new RefinePolicy(
                    SmithingSuiteConfig.RefineBalanced ? RefineGoal.Balanced : RefineGoal.HighestTier,
                    SmithingSuiteConfig.TargetBarsPerTier,
                    SmithingSuiteConfig.CharcoalReserve,
                    SmithingSuiteConfig.TierCurvePercent,
                    SmithingSuiteConfig.HardwoodReserve,
                    SmithingSuiteConfig.OreReserve));
        }

        /// <summary>
        /// The smelt guards as the player set them, for runs, bulk / hold Enter and the smelt boundary alike. The proof
        /// log names the two protection settings whenever they differ from what it named last.
        /// </summary>
        public static SmeltGuardRules CreateGuardRules(int maxSmeltValue)
        {
            var rules = new SmeltGuardRules(maxSmeltValue,
                SmithingSuiteConfig.ProtectFromQuality, SmithingSuiteConfig.KeepCraftedWeapons);
            ProofLog.SmeltRules(rules);
            return rules;
        }

        private static string NothingToDoMessage()
        {
            return new TextObject(
                "{=SmithingSuite_NothingToDo}Nobody in your party has the stamina or materials to smith right now.",
                null).ToString();
        }

        private static string NothingToDoLeftOutMessage(int count)
        {
            return new TextObject(
                    "{=SmithingSuite_NothingToDoLeftOut}Nothing to smith: {COUNT} weapon {?(COUNT > 1)}stacks are{?}stack is{\\?} left out in the Smithy overview.",
                    null)
                .SetTextVariable("COUNT", count)
                .ToString();
        }

        private static string ActionsRefusedMessage()
        {
            return new TextObject(
                "{=SmithingSuite_ActionsRefused}The game refused every planned smithing action. Check the inventory locks and try again.",
                null).ToString();
        }

        private static string RunFailedMessage()
        {
            return new TextObject("{=SmithingSuite_RunFailed}Smithing was interrupted.", null).ToString();
        }
    }
}
