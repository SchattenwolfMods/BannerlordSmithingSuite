using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SmithingSuite.Config
{
    /// <summary>What loading the settings found, and the chat texts about it. Engine-free.</summary>
    public sealed class SettingsReport
    {
        public const string BrokenNotice = "{=SmithingSuite_Cfg_Broken}Smithing Suite: the settings file cannot be read. Defaults apply and nothing is smelted or refined automatically: ";

        public const string LoadFailedNotice = "{=SmithingSuite_Cfg_LoadFailed}Smithing Suite: the settings could not be loaded. Nothing is smelted or refined automatically. The mod log has the details.";

        /// <summary>Why the overview plans nothing while the settings file pauses automatic smithing.</summary>
        public const string OverviewPausedText = "{=SmithingSuite_Overview_Gap_SettingsPaused}Nothing is smelted or refined automatically: the settings file has a problem. The mod log has the details.";

        /// <summary>Why the overview plans no smelt while only smelting is paused.</summary>
        public const string OverviewSmeltPausedText = "{=SmithingSuite_Overview_Gap_SmeltPaused}Nothing to smelt: automatic smelting is paused because of a problem with the settings. The mod log has the details.";

        /// <summary>What a run the player started says when the pause left it nothing to do.</summary>
        public const string PausedRunNotice = "{=SmithingSuite_Auto_Paused}Nothing smelted or refined: automatic smithing is paused because of a problem with the settings.";

        private const string InvalidPausesNotice = "{=SmithingSuite_Cfg_InvalidPaused}Smithing Suite: invalid values in the settings, so it neither smelts nor refines automatically: ";

        private const string InvalidDefaultsNotice = "{=SmithingSuite_Cfg_Invalid}Smithing Suite: invalid values in the settings, the defaults apply: ";

        // The loader's wording (UserConfigFile.LogInvalid), which stays identical to the reference loader.
        private static readonly Regex Rejected = new Regex(@"^config: invalid value (?<value>.*) for '(?<key>\w+)' in (?<path>.*) \(allowed: ");

        // Keys whose value holds back materials or stamina: their default may spend what the player wanted kept.
        private static readonly string[] Protective =
        {
            "CharcoalReserve", "HardwoodReserve", "OreReserve", SmithingSuiteUserSettings.SmeltShare, "WaitSmithingKeepStamina"
        };

        private SettingsReport(IReadOnlyList<string> logLines, IReadOnlyList<string> invalidValues, bool protectiveValueInvalid)
        {
            LogLines = logLines;
            InvalidValues = invalidValues;
            ProtectiveValueInvalid = protectiveValueInvalid;
        }

        /// <summary>The loader's log lines, for the caller to write to the mod's log.</summary>
        public IReadOnlyList<string> LogLines { get; }

        /// <summary>One entry per rejected value: "HardwoodReserve=250 (SmithingSuite.json)".</summary>
        public IReadOnlyList<string> InvalidValues { get; }

        /// <summary>True when a rejected value protects materials, so automatic smithing has to pause.</summary>
        public bool ProtectiveValueInvalid { get; }

        /// <summary>The start of the one chat line that names every rejected value; null when none was rejected.</summary>
        public string InvalidNotice => InvalidValues.Count == 0 ? null
            : ProtectiveValueInvalid ? InvalidPausesNotice : InvalidDefaultsNotice;

        public static SettingsReport Read(IReadOnlyList<string> loaderLog)
        {
            Match[] rejected = loaderLog.Select(line => Rejected.Match(line)).Where(match => match.Success).ToArray();
            string[] named = rejected
                .Select(m => m.Groups["key"].Value + "=" + m.Groups["value"].Value + " (" + Path.GetFileName(m.Groups["path"].Value) + ")")
                .Distinct()
                .ToArray();
            return new SettingsReport(loaderLog, named, rejected.Any(m => Protective.Contains(m.Groups["key"].Value)));
        }
    }
}
