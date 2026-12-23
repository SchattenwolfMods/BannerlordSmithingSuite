using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using SmithingSuite.Advisor;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// The proof log: short "[HH:mm:ss.fff] [PROOF] TAG key=value ..." lines that show from the log alone that a
    /// feature worked (decisions, results, clicks, summaries). Written when <see cref="SmithingSuiteConfig.ProofLog"/>
    /// is on, independent of verbose logging; the session header and the CONFIG line are always written. Formatting
    /// lives in the engine-free <see cref="ProofFormat"/>; this class only gates, stamps the time and writes.
    ///
    /// Like <see cref="SmithingLog"/> it MUST NEVER THROW. For a single event from UI or advisor code call
    /// <see cref="Event"/>: <c>ProofLog.Event("UI", "button", "ExecuteButton", "result", "confirm shown")</c>.
    /// </summary>
    public static class ProofLog
    {
        private static readonly DayAccumulator Day = new DayAccumulator();

        private static SmeltRuleMemory SmeltRuleNote = new SmeltRuleMemory();

        // The run in progress: what an aborted run (Execute threw) still needs for its RUN-END line.
        private static MaterialStock _runStockBefore;
        private static int _runSmelts;
        private static int _runRefines;
        private static int _runSpent;

        // One error line per session for a failing proof line, so a broken ProofLog is visible but cannot flood.
        private static bool _failureReported;

        /// <summary>
        /// The live MCM value when the settings exist (the Apply() bridge is not always run before a UI line),
        /// else the static config (tests, rig). Decision: <see cref="ProofGate"/>.
        /// </summary>
        public static bool Enabled
        {
            get
            {
                SmithingSuiteMcmSettings mcm = SmithingSuiteMcmSettings.Instance;
                return ProofGate.ShouldWrite(mcm == null ? (bool?)null : mcm.ProofLog, SmithingSuiteConfig.ProofLog, false);
            }
        }

        // A diagnostics line must never break the campaign, but a dropped line must not be silent either.
        private static void Failed(string where, Exception ex)
        {
            try
            {
                if (_failureReported)
                {
                    return;
                }

                _failureReported = true;
                SmithingLog.Error("ProofLog: " + where + " failed: " + ex.GetType().Name + " " + ex.Message);
            }
            catch
            {
                // SmithingLog.Error does not throw; this only guards the flag handling.
            }
        }

        private static string Now => DateTime.Now.ToString("HH:mm:ss.fff");

        /// <summary>
        /// One proof line with a tag and alternating key/value strings (values with spaces are quoted by the
        /// formatter), written promptly. A no-op when the proof log is off.
        /// </summary>
        public static void Event(string tag, params string[] keyValues)
        {
            try
            {
                if (Enabled)
                {
                    SmithingLog.Always(ProofFormat.Line(Now, tag, keyValues));
                }
            }
            catch (Exception ex)
            {
                Failed("Event " + tag, ex);
            }
        }

        /// <summary>
        /// A SMELT-RULES line when the smelt protection settings differ from the last ones logged (they can change after
        /// the CONFIG line). No-op when the proof log is off.
        /// </summary>
        public static void SmeltRules(SmeltGuardRules rules)
        {
            try
            {
                string[] changed = Enabled ? SmeltRuleNote.Changed(rules) : null;
                if (changed != null)
                {
                    SmithingLog.Always(ProofFormat.Line(Now, "SMELT-RULES", changed));
                }
            }
            catch (Exception ex)
            {
                Failed("SmeltRules", ex);
            }
        }

        /// <summary>One BULK line (Slice 16, D6) for a finished Shift / Ctrl smelt or refine. No-op when the proof log is off.</summary>
        public static void Bulk(string action, string what, BulkModifier modifier, BulkResult result, int staminaBefore, int staminaAfter)
        {
            try
            {
                if (Enabled)
                {
                    SmithingLog.Always(ProofFormat.Bulk(Now, action, what, modifier, result.Done, result.Stop, staminaBefore, staminaAfter));
                }
            }
            catch (Exception ex)
            {
                Failed("Bulk", ex);
            }
        }

        /// <summary>One HOLD line (Slice 18, D10) for a finished hold-Enter run. No-op when the proof log is off.</summary>
        public static void Hold(HoldAction action, string what, int done, BulkStop stop, int staminaBefore, int staminaAfter)
        {
            try
            {
                if (Enabled)
                {
                    SmithingLog.Always(ProofFormat.Hold(Now, action, what, done, stop, staminaBefore, staminaAfter));
                }
            }
            catch (Exception ex)
            {
                Failed("Hold", ex);
            }
        }

        /// <summary>
        /// Session header (always) and the CONFIG line with every MCM value (always), once per campaign start.
        /// Applies the MCM settings first so the values are the effective ones.
        /// </summary>
        public static void SessionStart(bool uiExtenderOk)
        {
            SmeltRuleNote = new SmeltRuleMemory();
            try
            {
                SmithingSuiteMcmSettings.Apply();
                Day.Reset();
                _failureReported = false;

                string version;
                string commit;
                var info = (AssemblyInformationalVersionAttribute)Attribute.GetCustomAttribute(
                    typeof(ProofLog).Assembly, typeof(AssemblyInformationalVersionAttribute));
                LogMarkers.SplitInformationalVersion(info == null ? null : info.InformationalVersion, out version, out commit);

                bool hasSettings = SmithingSuiteMcmSettings.Instance != null;
                SmithingLog.Buffer(LogMarkers.FormatSessionStart(Now, version, commit,
                    hasSettings ? SmithingSuiteConfig.ProofLog : (bool?)null,
                    hasSettings ? SmithingSuiteConfig.VerboseLogging : (bool?)null,
                    uiExtenderOk));
                // Header and CONFIG are exempt from the switch (ProofGate: isHeaderOrError), so no gate call here.
                var configPairs = new List<string>(new[]
                {
                    "proof", ProofFormat.OnOff(SmithingSuiteConfig.ProofLog),
                    "verbose", ProofFormat.OnOff(SmithingSuiteConfig.VerboseLogging),
                    "log_to_screen", ProofFormat.OnOff(SmithingSuiteConfig.LogToScreen),
                    "smelt_share", Int(SmithingSuiteConfig.SmeltStaminaSharePercent),
                    "max_smelt_value", Int(SmithingSuiteConfig.MaxSmeltValue),
                    "refine_goal", SmithingSuiteConfig.RefineBalanced ? "balanced" : "highest",
                    "refine_target", Int(SmithingSuiteConfig.TargetBarsPerTier),
                    "charcoal_reserve", Int(SmithingSuiteConfig.CharcoalReserve),
                    "curve", Int(SmithingSuiteConfig.TierCurvePercent),
                    "hardwood_reserve", Int(SmithingSuiteConfig.HardwoodReserve),
                    "hold_enter", ProofFormat.OnOff(SmithingSuiteConfig.HoldEnterRepeat),
                    "travel_stamina", ProofFormat.OnOff(SmithingSuiteConfig.TravelStaminaEnabled),
                    "travel_rate", ProofFormat.Number(SmithingSuiteConfig.TravelStaminaMultiplier),
                    "adv_eval_budget", Int(SmithingSuiteConfig.AdvisorEvaluationBudget),
                    "adv_time_ms", Int(SmithingSuiteConfig.AdvisorTimeBudgetMs),
                    "foot_damage", ProofFormat.Number(ScoreWeights.OnFootEffectiveDamageWeight),
                    "foot_speed", ProofFormat.Number(ScoreWeights.OnFootAttackSpeedWeight),
                    "foot_reach", ProofFormat.Number(ScoreWeights.OnFootReachWeight),
                    "foot_handling", ProofFormat.Number(ScoreWeights.OnFootHandlingWeight),
                    "mount_damage", ProofFormat.Number(ScoreWeights.MountedEffectiveDamageWeight),
                    "mount_speed", ProofFormat.Number(ScoreWeights.MountedAttackSpeedWeight),
                    "mount_reach", ProofFormat.Number(ScoreWeights.MountedReachWeight),
                    "mount_handling", ProofFormat.Number(ScoreWeights.MountedHandlingWeight)
                });
                if (SmithingSuiteConfig.OreReserve > 0)
                {
                    // Only when set, so a default (0) CONFIG line stays as it was before Slice 20.
                    int at = configPairs.IndexOf("hardwood_reserve") + 2;
                    configPairs.Insert(at, Int(SmithingSuiteConfig.OreReserve));
                    configPairs.Insert(at, "ore_reserve");
                }

                int afterValueLimit = configPairs.IndexOf("max_smelt_value") + 2;
                configPairs.InsertRange(afterValueLimit, SmeltRuleMemory.Pairs(new SmeltGuardRules(
                    SmithingSuiteConfig.MaxSmeltValue, SmithingSuiteConfig.ProtectFromQuality, SmithingSuiteConfig.KeepCraftedWeapons)));
                SmithingLog.Always(ProofFormat.Line(Now, "CONFIG", configPairs.ToArray()));
            }
            catch (Exception ex)
            {
                Failed("SessionStart", ex);
            }
        }

        /// <summary>
        /// RUN line at the start of a run. <paramref name="source"/> is "menu-auto" (one-click town entry) or
        /// "window" (overview). Buffered: the caller's SmithingLog.EndRun writes it with the rest of the run.
        /// </summary>
        public static void RunStart(string source, string settlement, RunPreview preview)
        {
            try
            {
                if (Enabled && preview != null)
                {
                    ResetRun(preview.Before.Stock);
                    SmithingLog.Buffer(ProofFormat.RunStart(Now, source, settlement, preview.SmeltSharePercent,
                        preview.Before.Smiths, CountLeftOut(preview), preview.Options.Refine));
                }
            }
            catch (Exception ex)
            {
                Failed("RunStart", ex);
            }
        }

        private static void ResetRun(MaterialStock stockBefore)
        {
            _runStockBefore = stockBefore;
            _runSmelts = 0;
            _runRefines = 0;
            _runSpent = 0;
        }

        /// <summary>
        /// RUN line of a design-missing refine (SPEC-SLICE17 D6): source=design-missing, the smiths, what the design is
        /// missing ("Iron2:2,Charcoal:1") and the charcoal reserve. Buffered like <see cref="RunStart"/>.
        /// </summary>
        public static void DesignRunStart(string settlement, IReadOnlyList<SmithSnapshot> smiths, MaterialStock stock, DesignRefinePlan plan)
        {
            try
            {
                if (Enabled)
                {
                    ResetRun(stock);
                    var parts = new List<string>();
                    foreach (KeyValuePair<int, int> missing in plan.MissingList)
                    {
                        parts.Add(MaterialNames.Name(missing.Key) + ":" + Int(missing.Value));
                    }

                    SmithingLog.Buffer(ProofFormat.RunStart(Now, "design-missing", settlement, 0, smiths, 0, null,
                        string.Join(",", parts), plan.Reserve));
                }
            }
            catch (Exception ex)
            {
                Failed("DesignRunStart", ex);
            }
        }

        /// <summary>The SMELT/REFINE lines of one replay (called by <see cref="SmithingLogTrace"/>).</summary>
        internal static void RunActions(ProofActionLog actions)
        {
            try
            {
                if (!Enabled)
                {
                    return;
                }

                foreach (string line in actions.Format(Now))
                {
                    SmithingLog.Buffer(line);
                }

                _runSmelts += actions.SmeltCount;
                _runRefines += actions.RefineCount;
                _runSpent += actions.StaminaSpent;
            }
            catch (Exception ex)
            {
                Failed("RunActions", ex);
            }
        }

        // Only left-out keys that name a stack of this run; a stale key (the stack is gone) matches nothing and is not counted.
        private static int CountLeftOut(RunPreview preview)
        {
            var present = new HashSet<string>();
            foreach (SmeltCandidate candidate in preview.Before.Candidates)
            {
                present.Add(candidate.StackKey);
            }

            int count = 0;
            foreach (string key in preview.ExcludedStacks)
            {
                if (present.Contains(key))
                {
                    count++;
                }
            }

            return count;
        }

        /// <summary>
        /// RUN-END line and the day's totals. <paramref name="outcome"/> is null when the run threw while executing: the
        /// line then says aborted, carries the actions performed before the failure and the material change measured
        /// through <paramref name="connector"/> (guarded). <paramref name="reason"/> is the stable code
        /// (<see cref="ProofFormat.RunEndReason"/>), <paramref name="note"/> the text the player saw when nothing ran,
        /// stale, or the run failed (null otherwise).
        /// </summary>
        public static void RunEnd(RunOutcome outcome, string reason, string note, ISmithingConnector connector)
        {
            try
            {
                if (!Enabled)
                {
                    return;
                }

                if (outcome == null)
                {
                    RunEndAborted(note, connector);
                    return;
                }

                int smelted = 0;
                int refined = 0;
                int spent = 0;
                if (outcome.Report != null)
                {
                    foreach (RunReportEntry entry in outcome.Report.Entries)
                    {
                        smelted += entry.Smelted;
                        refined += entry.Refined;
                        spent += entry.StaminaSpent;
                    }
                }

                bool ran = !outcome.IsStale;
                SmithingLog.Buffer(ProofFormat.RunEnd(Now, smelted, refined, spent,
                    ran ? outcome.Planned : 0, ran ? outcome.Refused : 0,
                    ran ? outcome.MaterialsBefore : null, ran ? outcome.MaterialsAfter : null,
                    reason, note));
                if (ran)
                {
                    Day.AddRun(smelted, refined, spent, outcome.MaterialsBefore, outcome.MaterialsAfter);
                }
            }
            catch (Exception ex)
            {
                Failed("RunEnd", ex);
            }
        }

        private static void RunEndAborted(string note, ISmithingConnector connector)
        {
            MaterialStock after = null;
            try
            {
                after = connector == null ? null : connector.GetMaterialStock();
            }
            catch (Exception ex)
            {
                // The change stays unmeasured; the line still says the run was aborted.
                Failed("RunEnd stock read", ex);
            }

            SmithingLog.Buffer(ProofFormat.RunEndAborted(Now, _runSmelts, _runRefines, _runSpent, _runStockBefore, after, note));
            Day.AddRun(_runSmelts, _runRefines, _runSpent, _runStockBefore, after);
        }

        /// <summary>Stamina one hero recovered while travelling this hour; shows up in the DAY line.</summary>
        public static void TravelRecovered(string heroId, int gain)
        {
            try
            {
                if (Enabled)
                {
                    Day.AddTravel(heroId, gain);
                }
            }
            catch (Exception ex)
            {
                Failed("TravelRecovered", ex);
            }
        }

        /// <summary>One WAIT line for a wait-run tick that did work, and its share of the DAY line. No-op when the proof log is off.</summary>
        public static void WaitTick(int day, int hour, string settlement, WaitScope scope, int staminaBefore, int staminaAfter,
            int refined, int smelted, int staminaSpent, MaterialStock before, MaterialStock after, long ms, string stop)
        {
            try
            {
                Day.AddWait(refined, smelted, staminaSpent);
                if (Enabled)
                {
                    SmithingLog.Always(ProofFormat.WaitTick(Now, day, hour, settlement, scope, staminaBefore, staminaAfter,
                        refined, smelted, before, after, ms, stop));
                }
            }
            catch (Exception ex)
            {
                Failed("WaitTick", ex);
            }
        }

        /// <summary>One WAIT-END line when a wait that ran at least one tick ends. No-op when the proof log is off.</summary>
        public static void WaitEnd(string settlement, int ticks, int refined, int smelted, int staminaSpent, string skips)
        {
            try
            {
                if (Enabled)
                {
                    SmithingLog.Always(ProofFormat.WaitEnd(Now, settlement, ticks, refined, smelted, staminaSpent, skips));
                }
            }
            catch (Exception ex)
            {
                Failed("WaitEnd", ex);
            }
        }

        /// <summary>Writes the DAY line when something happened since the last one, then starts a new day.</summary>
        public static void WriteDay()
        {
            try
            {
                string line = Day.Format(Now, ClosedDay());
                if (line != null && Enabled)
                {
                    SmithingLog.Always(line);
                }
            }
            catch (Exception ex)
            {
                Failed("WriteDay", ex);
            }
        }

        // The campaign day the daily tick closes: the tick fires when the new day begins, so the hour before it is
        // the last hour of the closed day ("Y1084-S2-D5" = year, season index, day of season). "?" outside a campaign.
        private static string ClosedDay()
        {
            try
            {
                if (Campaign.Current == null)
                {
                    return "?";
                }

                CampaignTime closed = CampaignTime.Now - CampaignTime.Hours(1f);
                return "Y" + Int(closed.GetYear) + "-S" + Int((int)closed.GetSeasonOfYear) + "-D" + Int(closed.GetDayOfSeason + 1);
            }
            catch
            {
                return "?";
            }
        }

        private static string Int(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
