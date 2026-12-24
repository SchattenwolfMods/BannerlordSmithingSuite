using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using SmithingSuite.Advisor;
using SmithingSuite.Config;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TestRig.Harness.Logic;
using Path = System.IO.Path;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Health scenario (time stopped, no Days steps): the mod's campaign behaviors are registered
    /// and its one town-menu option ("smithingsuite_auto") is present exactly once, directly after
    /// vanilla's "town_smithy"; the retired "smithingsuite_overview" and "smithingsuite_town" options are gone.
    /// The mod registers no GameModels, so there is no model check. Settings: the MCM page holds only the two
    /// in-game switches, and expert values read from a settings file (a temp one, the player's is never written)
    /// stay in force when the MCM values are applied.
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
            CheckSettings(ctx);

            CheckLogGrowth(ctx);
            yield break;
        }

        private static void CheckSettings(IScenarioContext ctx)
        {
            // The properties MCM builds its page from: those with a SettingProperty attribute other than the group.
            string page = string.Join(", ", typeof(SmithingSuiteMcmSettings)
                .GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
                .Where(p => p.GetCustomAttributes(false).Select(a => a.GetType().Name)
                    .Any(n => n.StartsWith("SettingProperty", StringComparison.Ordinal) && n != "SettingPropertyGroupAttribute"))
                .Select(p => p.Name)
                .OrderBy(n => n, StringComparer.Ordinal));
            ctx.Check("mcm.two-settings", page == "MaxSmeltValue, TravelStaminaEnabled",
                "the mod options page holds MaxSmeltValue and TravelStaminaEnabled only", page);

            FieldInfo field = typeof(UserSettings).GetField("_file", BindingFlags.Static | BindingFlags.NonPublic);
            var loaded = field == null ? null : (UserConfigFile)field.GetValue(null);
            ctx.Check("settings.loaded", loaded != null, "the settings file was loaded at game start", loaded != null ? "ok" : "not loaded");
            if (loaded == null)
            {
                return;
            }

            string directory = Path.Combine(Path.GetTempPath(), "smithingsuite-rig-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(directory, "SchattenwolfMods"));
                File.WriteAllText(Path.Combine(directory, "SchattenwolfMods", SmithingSuiteUserSettings.ModuleId + ".json"),
                    "{ \"CharcoalReserve\": 37, \"AdvisorFrameBudgetMs\": 7, \"HoldEnterRepeat\": false, \"MountedReachWeight\": 2.5 }");
                // The same two calls UserSettings.Load makes, then the MCM bridge every run uses.
                SmithingSuiteUserSettings.Apply(UserConfigFile.Load(directory, SmithingSuiteUserSettings.ModuleId,
                    SmithingSuiteUserSettings.Keys(text => text), null));
                SmithingSuiteMcmSettings.Apply();
                string actual = "CharcoalReserve " + SmithingSuiteConfig.CharcoalReserve + ", AdvisorFrameBudgetMs " + SmithingSuiteConfig.AdvisorFrameBudgetMs
                    + ", HoldEnterRepeat " + SmithingSuiteConfig.HoldEnterRepeat + ", MountedReachWeight " + ScoreWeights.MountedReachWeight.ToString(CultureInfo.InvariantCulture);
                ctx.Check("settings.expert-from-file",
                    actual == "CharcoalReserve 37, AdvisorFrameBudgetMs 7, HoldEnterRepeat False, MountedReachWeight 2.5",
                    "the file's values are in force after the MCM apply", actual);
            }
            finally
            {
                SmithingSuiteUserSettings.Apply(loaded);
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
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
            string line;
            int lineEnd;
            bool fresh = LastSessionHeader(ReadFrom(0) ?? string.Empty, out line, out lineEnd);

            ctx.Check("log.session-start-line", line != null && line.Contains("SmithingSuite ") && line.Contains(" proof=") && line.Contains(" verbose=")
                    && line.Contains(" UIExtenderEx=") && !line.Contains(LogMarkers.ErrorTag) && fresh,
                "the log holds a 'SmithingSuite <version> commit=... proof=... verbose=... UIExtenderEx=...' header line written by this game process", line ?? "no such line");
        }

        // The last session header line of the log (the one with " commit="), its end offset, and whether its time of day
        // is from this game process (between its start and now; across midnight any time is accepted).
        private static bool LastSessionHeader(string log, out string line, out int lineEnd)
        {
            const string Marker = " commit=";
            line = null;
            lineEnd = -1;
            int at = log.LastIndexOf(Marker, StringComparison.Ordinal);
            if (at < 0)
            {
                return false;
            }

            int lineStart = log.LastIndexOf('\n', at) + 1;
            lineEnd = log.IndexOf('\n', at);
            line = (lineEnd < 0 ? log.Substring(lineStart) : log.Substring(lineStart, lineEnd - lineStart)).Trim();
            TimeSpan written;
            if (line.Length > 13 && line[0] == '[' && TimeSpan.TryParse(line.Substring(1, 12), out written))
            {
                TimeSpan processStart = System.Diagnostics.Process.GetCurrentProcess().StartTime.TimeOfDay - TimeSpan.FromSeconds(1);
                TimeSpan now = DateTime.Now.TimeOfDay + TimeSpan.FromSeconds(1);
                return processStart <= now ? written >= processStart && written <= now : true;
            }

            return false;
        }

        // AC1: the CONFIG line directly follows this process's session header (same freshness rule as the header
        // check); with the default config the proof log is on.
        private static void CheckConfigLine(IScenarioContext ctx)
        {
            string log = ReadFrom(0) ?? string.Empty;
            string header;
            int headerEnd;
            bool fresh = LastSessionHeader(log, out header, out headerEnd);
            string next = null;
            if (fresh && headerEnd >= 0 && headerEnd + 1 < log.Length)
            {
                int nextEnd = log.IndexOf('\n', headerEnd + 1);
                next = (nextEnd < 0 ? log.Substring(headerEnd + 1) : log.Substring(headerEnd + 1, nextEnd - headerEnd - 1)).Trim();
            }

            ctx.Check("log.config-line", next != null && next.Contains("[PROOF] CONFIG ") && next.Contains(" proof=on"),
                "the line right after this process's session header is '[PROOF] CONFIG ... proof=on ...' (default config: proof log on)",
                next ?? (fresh ? "no line after the header" : "no fresh session header"));
        }

        // AC5: with the switch off a proof event appends nothing. The switch is restored in finally.
        private static void CheckProofGate(IScenarioContext ctx)
        {
            bool configBefore = SmithingSuiteConfig.ProofLog;
            long before;
            long afterOff;
            long afterOn;
            try
            {
                SmithingSuiteConfig.ProofLog = false;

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
