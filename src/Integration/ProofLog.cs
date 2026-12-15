using System;
using System.Globalization;
using System.Reflection;
using SmithingSuite.Advisor;
using SmithingSuite.Logic;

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

        public static bool Enabled => SmithingSuiteConfig.ProofLog;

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
            catch
            {
                // A diagnostics line must never break the campaign.
            }
        }

        /// <summary>
        /// Session header (always) and the CONFIG line with every MCM value (always), once per campaign start.
        /// Applies the MCM settings first so the values are the effective ones.
        /// </summary>
        public static void SessionStart(bool uiExtenderOk)
        {
            try
            {
                SmithingSuiteMcmSettings.Apply();
                Day.Reset();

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
                SmithingLog.Always(ProofFormat.Line(Now, "CONFIG",
                    "proof", ProofFormat.OnOff(SmithingSuiteConfig.ProofLog),
                    "verbose", ProofFormat.OnOff(SmithingSuiteConfig.VerboseLogging),
                    "log_to_screen", ProofFormat.OnOff(SmithingSuiteConfig.LogToScreen),
                    "smelt_share", Int(SmithingSuiteConfig.SmeltStaminaSharePercent),
                    "max_smelt_value", Int(SmithingSuiteConfig.MaxSmeltValue),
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
                    "mount_handling", ProofFormat.Number(ScoreWeights.MountedHandlingWeight)));
            }
            catch
            {
                // A diagnostics line must never break the campaign.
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
                    SmithingLog.Buffer(ProofFormat.RunStart(Now, source, settlement, preview.SmeltSharePercent,
                        preview.Before.Smiths, preview.ExcludedStacks.Count));
                }
            }
            catch
            {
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
            }
            catch
            {
            }
        }

        /// <summary>
        /// RUN-END line and the day's totals. <paramref name="outcome"/> is null when the run threw.
        /// <paramref name="note"/> is the text the player saw when nothing ran, stale, or the run failed (null otherwise).
        /// </summary>
        public static void RunEnd(RunOutcome outcome, string note)
        {
            try
            {
                if (!Enabled)
                {
                    return;
                }

                int smelted = 0;
                int refined = 0;
                int spent = 0;
                if (outcome != null && outcome.Report != null)
                {
                    foreach (RunReportEntry entry in outcome.Report.Entries)
                    {
                        smelted += entry.Smelted;
                        refined += entry.Refined;
                        spent += entry.StaminaSpent;
                    }
                }

                bool ran = outcome != null && !outcome.IsStale;
                SmithingLog.Buffer(ProofFormat.RunEnd(Now, smelted, refined, spent,
                    ran ? outcome.Planned : 0, ran ? outcome.Refused : 0,
                    ran ? outcome.MaterialsBefore : null, ran ? outcome.MaterialsAfter : null,
                    note));
                if (ran)
                {
                    Day.AddRun(smelted, refined, spent, outcome.MaterialsBefore, outcome.MaterialsAfter);
                }
            }
            catch
            {
            }
        }

        /// <summary>Stamina one hero recovered while travelling this hour; shows up in the DAY line.</summary>
        public static void TravelRecovered(string heroId, int gain)
        {
            if (Enabled)
            {
                Day.AddTravel(heroId, gain);
            }
        }

        /// <summary>Writes the DAY line when something happened since the last one, then starts a new day.</summary>
        public static void WriteDay()
        {
            try
            {
                string line = Day.Format(Now);
                if (line != null && Enabled)
                {
                    SmithingLog.Always(line);
                }
            }
            catch
            {
            }
        }

        private static string Int(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
