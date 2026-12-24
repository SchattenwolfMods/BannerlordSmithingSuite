using System;
using System.Collections.Generic;
using System.Diagnostics;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// Smithing while waiting (Slice 20, DESIGN-wait-auto-smithing): every in-game hour of a "Wait here for some time"
    /// in a town, the smiths in the party run the same plan as the Auto key for whatever stamina they have. Off by
    /// default (<see cref="SmithingSuiteConfig.WaitSmithingEnabled"/>). The decision is the engine-free
    /// <see cref="WaitSmithingGate"/>; this class only reads the engine into a <see cref="WaitGateInput"/>, runs the
    /// plan silently (<see cref="WaitTrace"/>: no per-action proof lines, no screen messages) and reports once when the
    /// wait ends. No save data: all state here is in memory and reset on every session launch.
    /// A failing tick never escapes into the hourly event; three failures in a row switch the feature off for the
    /// session (<see cref="WaitFailSafe"/>).
    /// </summary>
    public class WaitSmithingBehavior : CampaignBehaviorBase
    {
        // The vanilla option that ends "Wait here for some time" (GameMenuOption.IdString).
        private const string WaitLeaveOptionId = "wait_leave";
        private const string TownWaitMenuId = "town_wait_menus";

        private readonly ISmithingConnector _connector;
        private readonly WaitSummary _summary = new WaitSummary();
        private readonly WaitFailSafe _failSafe = new WaitFailSafe();
        private readonly WaitSkipCounter _skips = new WaitSkipCounter();

        private int _ticks;
        private int _refined;
        private int _smelted;
        private int _spent;
        private string _settlement = "?";
        private bool _errorLogged;

        // The silent trace of the tick in flight; null once its outcome is committed. A throwing run leaves its done work here.
        private WaitTrace _tickTrace;

        public WaitSmithingBehavior(ISmithingConnector connector)
        {
            _connector = connector;
        }

        public override void RegisterEvents()
        {
            CampaignEvents.HourlyTickEvent.AddNonSerializedListener(this, OnHourlyTick);
            CampaignEvents.GameMenuOptionSelectedEvent.AddNonSerializedListener(this, OnMenuOptionSelected);
            CampaignEvents.OnAfterSessionLaunchedEvent.AddNonSerializedListener(this, OnSessionLaunched);
        }

        public override void SyncData(IDataStore dataStore)
        {
            // Nothing to persist: a wait that ends by save/quit simply loses its summary.
        }

        private void OnSessionLaunched(CampaignGameStarter starter)
        {
            _summary.Clear();
            _failSafe.Reset();
            _skips.Clear();
            ResetCounters();
            _errorLogged = false;
            WaitMenuEntries.Register(starter);
        }

        private void OnMenuOptionSelected(GameMenu menu, GameMenuOption option)
        {
            if (option == null || option.IdString != WaitLeaveOptionId)
            {
                return;
            }

            try
            {
                EndWait();
            }
            catch (Exception ex)
            {
                LogOnce("WaitSmithingBehavior: ending the wait failed (logged once per campaign load): " + ex);
            }
        }

        private bool HasPending => _summary.HasContent || _ticks > 0;

        private void OnHourlyTick()
        {
            try
            {
                // Bridged on every tick like TravelStaminaBehavior: a toggle flipped in MCM mid-session must take effect now.
                SmithingSuiteMcmSettings.Apply();

                bool enabled = SmithingSuiteConfig.WaitSmithingEnabled;
                if (!enabled && !HasPending)
                {
                    // No wait to report: stale skips must not leak into the next wait.
                    _skips.Clear();
                    return;
                }

                _tickTrace = null;
                Tick(enabled);
                _failSafe.RecordSuccess();
            }
            catch (Exception ex)
            {
                // The party may already have changed by the actions done before the exception; the next tick re-plans from live state.
                RecordWorkBeforeError();
                bool nowDisabled = _failSafe.RecordFailure();
                LogOnce("WaitSmithingBehavior: hourly smithing failed (logged once per campaign load): " + ex);
                if (nowDisabled)
                {
                    SmithingLog.Error("WaitSmithingBehavior: " + WaitSmithing.MaxConsecutiveFailures
                        + " failures in a row - smithing while waiting is switched off until the next load.");
                }
            }
        }

        // Books what a throwing run had already executed (the trace hook of SmithingRun.Execute) into the summary, the
        // counters and a WAIT line with stop=error. Only counts are known: no report, so no iron tiers and no material
        // change; the stamina after is read live and the stamina before is derived (after + spent). Never throws.
        private void RecordWorkBeforeError()
        {
            WaitTrace trace = _tickTrace;
            _tickTrace = null;
            if (trace == null || trace.PerformedRefined + trace.PerformedSmelted <= 0)
            {
                return;
            }

            try
            {
                _summary.AddCounts(trace.PerformedRefined, trace.PerformedSmelted, trace.PerformedStamina);
                _ticks++;
                _refined += trace.PerformedRefined;
                _smelted += trace.PerformedSmelted;
                _spent += trace.PerformedStamina;

                int staminaAfter = TotalStamina(_connector.GetSmiths());
                CampaignTime now = CampaignTime.Now;
                WaitScope scope = SmithingSuiteConfig.WaitSmithingAlsoSmelt ? WaitScope.RefineAndSmelt : WaitScope.RefineOnly;
                ProofLog.WaitTick(now.GetDayOfSeason + 1, (int)now.CurrentHourInDay, _settlement, scope,
                    staminaAfter + trace.PerformedStamina, staminaAfter, trace.PerformedRefined, trace.PerformedSmelted,
                    trace.PerformedStamina, null, null, 0, "error");
            }
            catch (Exception ex)
            {
                LogOnce("WaitSmithingBehavior: recording the work before the failure failed (logged once per campaign load): " + ex);
            }
        }

        private void LogOnce(string message)
        {
            if (!_errorLogged)
            {
                _errorLogged = true;
                SmithingLog.Error(message);
            }
        }

        private void Tick(bool enabled)
        {
            if (Campaign.Current == null || PartyBase.MainParty?.MemberRoster == null)
            {
                return;
            }

            PlayerEncounter encounter = PlayerEncounter.Current;
            bool waiting = encounter != null && encounter.IsPlayerWaiting;
            if (!waiting)
            {
                // The wait is over (also covers an interrupted wait, which never selects wait_leave).
                EndWait();
                return;
            }

            if (!enabled)
            {
                // Switched off mid-wait: report what was done so far; nothing new runs.
                EndWait();
                return;
            }

            WaitGateDecision decision = WaitSmithingGate.Decide(ReadGate(true, _failSafe.IsDisabled));
            if (!decision.Run)
            {
                if (decision.Reason.EndsWait())
                {
                    // The wait is over or was left (an interrupted wait never selects wait_leave): report now.
                    EndWait();
                }
                else
                {
                    _skips.Add(decision.Reason);
                }

                return;
            }

            Settlement settlement = MobileParty.MainParty.CurrentSettlement;
            _settlement = settlement.Name != null ? settlement.Name.ToString() : "?";
            RunWaitSmithing();
        }

        private static WaitGateInput ReadGate(bool enabled, bool selfDisabled)
        {
            PlayerEncounter encounter = PlayerEncounter.Current;
            GameMenu menu = Campaign.Current.CurrentMenuContext?.GameMenu;
            bool inTownWaitMenu = menu != null && menu.StringId == TownWaitMenuId && menu.IsWaitActive;

            Settlement settlement = MobileParty.MainParty.CurrentSettlement;
            bool inTown = settlement != null && settlement.IsTown;

            bool canCraft = false;
            bool underSiege = false;
            if (inTown)
            {
                bool shouldBeDisabled;
                TextObject disabledText;
                canCraft = Campaign.Current.Models.SettlementAccessModel.CanMainHeroDoSettlementAction(
                    settlement, SettlementAccessModel.SettlementAction.Craft, out shouldBeDisabled, out disabledText)
                    && !shouldBeDisabled;
                // Vanilla's Craft check does not look at sieges.
                underSiege = settlement.IsUnderSiege;
            }

            bool screenOpen = !(Game.Current.GameStateManager.ActiveState is MapState);

            return new WaitGateInput(enabled, encounter != null && encounter.IsPlayerWaiting, inTownWaitMenu, inTown,
                canCraft, underSiege, screenOpen, selfDisabled);
        }

        private void RunWaitSmithing()
        {
            SmithingRunOptions options = SmithingBehavior.CreateRunOptions();
            WaitScope scope = SmithingSuiteConfig.WaitSmithingAlsoSmelt ? WaitScope.RefineAndSmelt : WaitScope.RefineOnly;
            if (scope == WaitScope.RefineOnly)
            {
                options = new SmithingRunOptions(0, options.GuardRules, options.Refine);
            }

            var floorConnector = new StaminaFloorConnector(_connector, SmithingSuiteConfig.WaitSmithingKeepStamina);
            var trace = new WaitTrace();
            _tickTrace = trace;
            var watch = Stopwatch.StartNew();

            RunPreview preview = SmithingRun.Preview(floorConnector, options, trace, SmithingSession.ExcludedStacks);
            if (preview.IsEmpty)
            {
                _skips.AddNothing();
                return;
            }

            int staminaBefore = TotalStamina(_connector.GetSmiths());
            RunOutcome outcome = SmithingRun.Execute(floorConnector, preview, options, trace, WaitSmithing.MaxActionsPerTick);
            watch.Stop();

            if (outcome.IsStale)
            {
                _skips.AddStale();
                return;
            }

            if (outcome.Report == null || outcome.Report.NothingHappened)
            {
                _skips.AddNothing();
                return;
            }

            int refined = 0;
            int smelted = 0;
            int spent = 0;
            foreach (RunReportEntry entry in outcome.Report.Entries)
            {
                refined += entry.Refined;
                smelted += entry.Smelted;
                spent += entry.StaminaSpent;
            }

            if (refined <= 0 && smelted <= 0)
            {
                _skips.AddNothing();
                return;
            }

            _tickTrace = null; // committed below; an exception after this point must not book the work twice
            _summary.Add(outcome);
            _ticks++;
            _refined += refined;
            _smelted += smelted;
            _spent += spent;

            int staminaAfter = TotalStamina(_connector.GetSmiths());
            CampaignTime now = CampaignTime.Now;
            ProofLog.WaitTick(now.GetDayOfSeason + 1, (int)now.CurrentHourInDay, _settlement, scope, staminaBefore, staminaAfter,
                refined, smelted, spent, outcome.MaterialsBefore, outcome.MaterialsAfter, watch.ElapsedMilliseconds,
                outcome.CapReached ? "cap" : "done");
        }

        private static int TotalStamina(IReadOnlyList<SmithSnapshot> smiths)
        {
            int total = 0;
            foreach (SmithSnapshot smith in smiths)
            {
                total += smith.Stamina;
            }

            return total;
        }

        // Ends the current wait: one green player message and one WAIT-END proof line, then back to a clean slate.
        private void EndWait()
        {
            try
            {
                if (_summary.HasContent)
                {
                    _connector.Report(SummaryMessage(_summary.Snapshot()), ReportTone.Positive);
                }

                if (_ticks > 0)
                {
                    ProofLog.WaitEnd(_settlement, _ticks, _refined, _smelted, _spent, _skips.Format());
                }
            }
            finally
            {
                // Also when Report throws: a stuck HasPending would throw again every hour.
                _summary.Clear();
                _skips.Clear();
                ResetCounters();
            }
        }

        private void ResetCounters()
        {
            _ticks = 0;
            _refined = 0;
            _smelted = 0;
            _spent = 0;
        }

        // "While you waited, your smiths refined 41 times (Iron 2: +9, Iron 3: +12) and smelted 12 weapons, spending 480 stamina."
        // Clauses with a zero count are left out; only tiers with a positive gain are listed.
        internal static string SummaryMessage(WaitSummaryData data)
        {
            return new TextObject("{=SmithingSuite_WaitSummary}While you waited, your smiths {WORK}, spending {STAMINA} stamina.", null)
                .SetTextVariable("WORK", WorkPhrase(data.Refined, data.Smelted, data.IronGainByTier))
                .SetTextVariable("STAMINA", data.StaminaSpent)
                .ToString();
        }

        /// <summary>"refined 3 times and smelted 2 weapons"; a zero count is left out.</summary>
        /// <param name="ironGainByTier">Listed behind the refine count when given.</param>
        internal static string WorkPhrase(int refinedCount, int smeltedCount, int[] ironGainByTier)
        {
            string work = null;
            if (refinedCount > 0)
            {
                var tiers = new List<string>();
                for (int tier = 1; ironGainByTier != null && tier <= WaitSummary.IronTiers; tier++)
                {
                    int gain = ironGainByTier[tier - 1];
                    if (gain > 0)
                    {
                        tiers.Add(new TextObject("{=SmithingSuite_WaitSummary_Tier}Iron {TIER}: +{COUNT}", null)
                            .SetTextVariable("TIER", tier)
                            .SetTextVariable("COUNT", gain)
                            .ToString());
                    }
                }

                work = new TextObject("{=SmithingSuite_WaitSummary_Refined}refined {REFINED} {?(REFINED > 1)}times{?}time{\\?}", null)
                    .SetTextVariable("REFINED", refinedCount)
                    .ToString();
                if (tiers.Count > 0)
                {
                    work += " " + new TextObject("{=SmithingSuite_WaitSummary_Tiers}({TIERS})", null)
                        .SetTextVariable("TIERS", string.Join(", ", tiers))
                        .ToString();
                }
            }

            if (smeltedCount > 0)
            {
                string smelted = new TextObject("{=SmithingSuite_WaitSummary_Smelted}smelted {SMELTED} {?(SMELTED > 1)}weapons{?}weapon{\\?}", null)
                    .SetTextVariable("SMELTED", smeltedCount)
                    .ToString();
                work = work == null
                    ? smelted
                    : new TextObject("{=SmithingSuite_WaitSummary_And}{FIRST} and {SECOND}", null)
                        .SetTextVariable("FIRST", work)
                        .SetTextVariable("SECOND", smelted)
                        .ToString();
            }

            return work ?? string.Empty;
        }
    }
}
