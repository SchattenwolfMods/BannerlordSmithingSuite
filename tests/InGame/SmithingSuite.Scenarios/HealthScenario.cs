using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Health scenario (time stopped, no Days steps): the mod's campaign behaviors are registered
    /// and its one town-menu option ("smithingsuite_auto") is present exactly once, directly after
    /// vanilla's "town_smithy"; the retired "smithingsuite_overview" and "smithingsuite_town" options are gone.
    /// The mod registers no GameModels, so there is no model check.
    /// </summary>
    public sealed class HealthScenario : IScenario
    {
        private const string MenuId = "town";
        private const string AnchorOptionId = "town_smithy";
        private const string OwnOptionId = "smithingsuite_auto";
        private const string RetiredOptionId = "smithingsuite_town";
        private const string RetiredOverviewOptionId = "smithingsuite_overview";

        // Same path as SmithingLog.LogFilePath (private there).
        private static readonly string LogFilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "Mount and Blade II Bannerlord", "SmithingSuite", "smithingsuite.log");

        // Error paths (SmithingBehavior.AutoTownConsequence, WeaponDesignAdvisorMixin,
        // EngineDesignEvaluator) call SmithingLog.Error, which writes a line carrying this tag
        // regardless of VerboseLogging, so the check is meaningful with default settings. Apart from
        // the session header, info and trace lines (e.g. the "UIExtenderEx unavailable"
        // optional-dependency note) are written only while VerboseLogging is on and are not errors.
        // The check covers error lines only.
        private static readonly string[] ErrorMarkers = { LogMarkers.ErrorTag };

        // The harness calls Run twice on the same instance: "@0" before the soak, "@N" after it.
        private long? _logLengthAtStart;

        public string Id => "smithingsuite.health";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            // GetCampaignBehavior<T> matches by "is T", so the typed reference proves registration.
            SmithingBehavior smithing = Campaign.Current.GetCampaignBehavior<SmithingBehavior>();
            ctx.Check("behavior.SmithingBehavior", smithing != null,
                "SmithingBehavior registered", smithing != null ? "ok" : "null");

            TravelStaminaBehavior travel = Campaign.Current.GetCampaignBehavior<TravelStaminaBehavior>();
            ctx.Check("behavior.TravelStaminaBehavior", travel != null,
                "TravelStaminaBehavior registered", travel != null ? "ok" : "null");

            CheckTownMenu(ctx);

            CheckLogGrowth(ctx);
            yield break;
        }

        private void CheckLogGrowth(IScenarioContext ctx)
        {
            if (_logLengthAtStart == null)
            {
                // First call (@0): a missing log counts as length 0.
                _logLengthAtStart = GetLogLength();
                ctx.Log("mod log length at start: " + _logLengthAtStart + " bytes (" + LogFilePath + ")");
                CheckSessionStartLine(ctx);
                CheckConfigLine(ctx);
                CheckProofGate(ctx);
                return;
            }

            long start = _logLengthAtStart.Value;
            long end = GetLogLength();
            if (end < start)
            {
                // SmithingLog rotated the file (5 MB) during the soak; the rotated content is in
                // smithingsuite.log.old and the new file holds only newer lines, so read it whole.
                ctx.Log("mod log shrank (" + start + " -> " + end + " bytes), rotated; scanning the new file from 0");
                start = 0;
            }

            string appended = ReadFrom(start);
            string found = null;
            if (appended == null)
            {
                found = "log unreadable";
            }
            else
            {
                foreach (string marker in ErrorMarkers)
                {
                    if (appended.IndexOf(marker, StringComparison.Ordinal) >= 0)
                    {
                        found = marker;
                        break;
                    }
                }
            }

            ctx.Check("log.no-error-markers", found == null,
                "no error marker in the " + (end - start) + " bytes appended since @0 (" + string.Join(" | ", ErrorMarkers) + ")",
                found ?? "none");
        }

        // The session header (LogMarkers.FormatSessionStart: version, commit, proof/verbose state, UIExtenderEx) is written
        // at every campaign start even with every logging switch off. The log survives between jobs, so the last such line must carry a time of day from this game
        // process (between its start and now); across midnight any time is accepted.
        private static void CheckSessionStartLine(IScenarioContext ctx)
        {
            string log = ReadFrom(0) ?? string.Empty;
            const string Marker = " commit=";
            int at = log.LastIndexOf(Marker, StringComparison.Ordinal);
            string line = null;
            bool fresh = false;
            if (at >= 0)
            {
                int lineStart = log.LastIndexOf('\n', at) + 1;
                int lineEnd = log.IndexOf('\n', at);
                line = (lineEnd < 0 ? log.Substring(lineStart) : log.Substring(lineStart, lineEnd - lineStart)).Trim();
                TimeSpan written;
                if (line.Length > 13 && line[0] == '[' && TimeSpan.TryParse(line.Substring(1, 12), out written))
                {
                    TimeSpan processStart = System.Diagnostics.Process.GetCurrentProcess().StartTime.TimeOfDay - TimeSpan.FromSeconds(1);
                    TimeSpan now = DateTime.Now.TimeOfDay + TimeSpan.FromSeconds(1);
                    fresh = processStart <= now ? written >= processStart && written <= now : true;
                }
            }

            ctx.Check("log.session-start-line", line != null && line.Contains("SmithingSuite ") && line.Contains(" proof=") && line.Contains(" verbose=")
                    && line.Contains(" UIExtenderEx=") && !line.Contains(LogMarkers.ErrorTag) && fresh,
                "the log holds a 'SmithingSuite <version> commit=... proof=... verbose=... UIExtenderEx=...' header line written by this game process", line ?? "no such line");
        }

        // AC1: the CONFIG line follows the session header; with the default config the proof log is on.
        private static void CheckConfigLine(IScenarioContext ctx)
        {
            string log = ReadFrom(0) ?? string.Empty;
            string line = null;
            foreach (string candidate in log.Split('\n'))
            {
                if (candidate.Contains("[PROOF] CONFIG "))
                {
                    line = candidate.Trim();
                }
            }

            ctx.Check("log.config-line", line != null && line.Contains(" proof=on"),
                "the log holds a '[PROOF] CONFIG ... proof=on ...' line (default config: proof log on)", line ?? "no CONFIG line");
        }

        // AC5: with the switch off a proof event appends nothing. Both the static config and the MCM instance value are set
        // (whichever the gate reads) and restored in finally.
        private static void CheckProofGate(IScenarioContext ctx)
        {
            bool configBefore = SmithingSuiteConfig.ProofLog;
            SmithingSuiteMcmSettings mcm = SmithingSuiteMcmSettings.Instance;
            bool mcmBefore = mcm != null && mcm.ProofLog;
            long before;
            long afterOff;
            long afterOn;
            try
            {
                SmithingSuiteConfig.ProofLog = false;
                if (mcm != null)
                {
                    mcm.ProofLog = false;
                }

                before = GetLogLength();
                ProofLog.Event("UI", "button", "rig-gate-probe", "result", "must not appear");
                afterOff = GetLogLength();

                // Control: the same call with the switch on does append, so "nothing appended" is not an unreadable log.
                SmithingSuiteConfig.ProofLog = true;
                ProofLog.Event("UI", "button", "rig-gate-probe", "result", "control line");
                afterOn = GetLogLength();
            }
            finally
            {
                SmithingSuiteConfig.ProofLog = configBefore;
                if (mcm != null)
                {
                    mcm.ProofLog = mcmBefore;
                }
            }

            ctx.Check("log.proof-gate-off", afterOff == before && afterOn > afterOff,
                "with ProofLog=false a proof event appends 0 bytes, with it on (control) it appends",
                "off: " + (afterOff - before) + " bytes, on: " + (afterOn - afterOff) + " bytes");
        }

        private static long GetLogLength()
        {
            try
            {
                return File.Exists(LogFilePath) ? new FileInfo(LogFilePath).Length : 0;
            }
            catch (IOException)
            {
                return 0;
            }
        }

        // Returns null when the file cannot be read.
        private static string ReadFrom(long offset)
        {
            try
            {
                if (!File.Exists(LogFilePath))
                {
                    return string.Empty;
                }

                using (FileStream stream = new FileStream(LogFilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    stream.Seek(offset, SeekOrigin.Begin);
                    using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                    {
                        return reader.ReadToEnd();
                    }
                }
            }
            catch (IOException)
            {
                return null;
            }
        }

        private static void CheckTownMenu(IScenarioContext ctx)
        {
            GameMenu menu = Campaign.Current.GameMenuManager.GetGameMenu(MenuId);
            ctx.Check("menu.town", menu != null, "game menu '" + MenuId + "' exists", menu != null ? "ok" : "null");
            if (menu == null)
            {
                return;
            }

            int ownCount = 0;
            int retiredCount = 0;
            int retiredOverviewCount = 0;
            int ownIndex = -1;
            int anchorIndex = -1;
            int position = 0;
            foreach (GameMenuOption option in menu.MenuOptions)
            {
                if (option.IdString == OwnOptionId)
                {
                    ownCount++;
                    if (ownIndex < 0)
                    {
                        ownIndex = position;
                    }
                }
                else if (option.IdString == RetiredOptionId)
                {
                    retiredCount++;
                }
                else if (option.IdString == RetiredOverviewOptionId)
                {
                    retiredOverviewCount++;
                }
                else if (option.IdString == AnchorOptionId && anchorIndex < 0)
                {
                    anchorIndex = position;
                }

                position++;
            }

            ctx.Check("menu.option-once", ownCount == 1, OwnOptionId + " occurs exactly once", ownCount.ToString());
            ctx.Check("menu.retired-option-absent", retiredCount == 0, RetiredOptionId + " is absent", retiredCount.ToString());
            ctx.Check("menu.retired-overview-option-absent", retiredOverviewCount == 0, RetiredOverviewOptionId + " is absent", retiredOverviewCount.ToString());

            bool anchored = anchorIndex >= 0 && ownIndex == anchorIndex + 1;
            ctx.Check("menu.option-after-anchor", anchored,
                OwnOptionId + " directly after " + AnchorOptionId,
                OwnOptionId + " at " + ownIndex + ", " + AnchorOptionId + " at " + anchorIndex);
        }
    }
}
