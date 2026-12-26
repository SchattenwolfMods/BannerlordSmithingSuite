using System;
using System.Collections.Generic;
using System.IO;
using SmithingSuite.Advisor;

namespace SmithingSuite.Config
{
    /// <summary>
    /// The expert settings of this mod: the keys of <c>SchattenwolfMods\SmithingSuite.json</c> (the player's file) and
    /// of <c>SmithingSuite.ingame.json</c> (values set by the overview slider and the wait menu), and their way into
    /// <see cref="SmithingSuiteConfig"/> and <see cref="ScoreWeights"/>. Key names are the former MCM property names,
    /// so the one-time takeover of the old MCM file needs no mapping. Engine-free.
    /// </summary>
    public static class SmithingSuiteUserSettings
    {
        public const string ModuleId = "SmithingSuite";

        public const string SmeltShare = "SmeltStaminaSharePercent";
        public const string AdvisorOnlyCraftable = "AdvisorOnlyCraftable";
        public const string WaitSmithing = "WaitSmithingEnabled";
        public const string WaitAlsoSmelt = "WaitSmithingAlsoSmelt";

        /// <summary>Where MCM v5 stored the settings of this mod (json2, one flat object).</summary>
        public static string OldMcmPath(string configsDirectory) =>
            Path.Combine(configsDirectory, "ModSettings", "Global", ModuleId, ModuleId + "_v1.json");

        /// <param name="text">Turns "{=id}English" into the player's language; used for the comments of the file.</param>
        public static IReadOnlyList<UserConfigKey> Keys(Func<string, string> text)
        {
            Func<string> C(string marked) => () => text(marked);
            return new[]
            {
                UserConfigKey.Bool("RefineBalanced", true, C("{=SmithingSuite_Cfg_RefineBalanced}true: refine the iron you are shortest of first. false: always refine the highest tier.")),
                UserConfigKey.Int("TargetBarsPerTier", 10, 0, 100, C("{=SmithingSuite_Cfg_TargetBars}Ingots wanted per iron tier.")),
                UserConfigKey.Int("TierCurvePercent", 100, 10, 100, C("{=SmithingSuite_Cfg_TierCurve}Each higher tier keeps this percent of the tier below it (100 = all tiers the same).")),
                UserConfigKey.Int("CharcoalReserve", 5, 0, 50, C("{=SmithingSuite_Cfg_CharcoalReserve}Charcoal that automatic smithing never uses.")),
                UserConfigKey.Int("HardwoodReserve", 0, 0, 200, C("{=SmithingSuite_Cfg_HardwoodReserve}Hardwood that automatic smithing never uses.")),
                UserConfigKey.Int("OreReserve", 0, 0, 200, C("{=SmithingSuite_Cfg_OreReserve}Iron ore that automatic smithing never uses.")),
                UserConfigKey.Number("TravelStaminaMultiplier", 1.0, 0, 2, C("{=SmithingSuite_Cfg_TravelRate}Stamina recovered while travelling, compared with resting in a town (1 = the same).")),
                UserConfigKey.Int("WaitSmithingKeepStamina", 0, 0, 100, C("{=SmithingSuite_Cfg_KeepStamina}Stamina that smithing while waiting leaves to every smith.")),
                UserConfigKey.Bool("HoldEnterRepeat", true, C("{=SmithingSuite_Cfg_HoldEnter}Holding Enter repeats forging.")),
                UserConfigKey.Int("AdvisorFrameBudgetMs", 8, 2, 30, C("{=SmithingSuite_Cfg_FrameBudget}Milliseconds per frame the design search may use.")),
                Weight("OnFootEffectiveDamageWeight", 1.0, C("{=SmithingSuite_Cfg_FootDamage}On foot: how much damage counts.")),
                Weight("OnFootAttackSpeedWeight", 1.0, C("{=SmithingSuite_Cfg_FootSpeed}On foot: how much attack speed counts.")),
                Weight("OnFootReachWeight", 0.2, C("{=SmithingSuite_Cfg_FootReach}On foot: how much reach counts.")),
                Weight("OnFootHandlingWeight", 0.5, C("{=SmithingSuite_Cfg_FootHandling}On foot: how much handling counts.")),
                Weight("MountedEffectiveDamageWeight", 1.0, C("{=SmithingSuite_Cfg_MountDamage}Mounted: how much damage counts.")),
                Weight("MountedAttackSpeedWeight", 0.4, C("{=SmithingSuite_Cfg_MountSpeed}Mounted: how much attack speed counts.")),
                Weight("MountedReachWeight", 0.6, C("{=SmithingSuite_Cfg_MountReach}Mounted: how much reach counts.")).DefaultWas(1.2),
                Weight("MountedHandlingWeight", 0.3, C("{=SmithingSuite_Cfg_MountHandling}Mounted: how much handling counts.")),
                UserConfigKey.Bool("VerboseLogging", false, C("{=SmithingSuite_Cfg_Verbose}Write every smithing step to the log file.")),
                UserConfigKey.Bool("ProofLog", Logic.BuildDefaults.ProofLogDefault, C("{=SmithingSuite_Cfg_ProofLog}Write the short result lines to the log file.")),
                UserConfigKey.Int(SmeltShare, 50, 0, 100, null).ButtonValue(),
                UserConfigKey.Bool(WaitSmithing, false, null).ButtonValue(),
                UserConfigKey.Bool(WaitAlsoSmelt, false, null).ButtonValue(),
                UserConfigKey.Bool(AdvisorOnlyCraftable, false, null).ButtonValue()
            };
        }

        private static UserConfigKey Weight(string name, double defaultValue, Func<string> comment) =>
            UserConfigKey.Number(name, defaultValue, 0, 3, comment);

        /// <summary>
        /// Stores a value set in the game; false when it could not be saved. The loader's line about that goes to
        /// <paramref name="log"/> at once, not at the next campaign start.
        /// </summary>
        public static bool SetInGame(UserConfigFile file, string name, object value, Action<string> log)
        {
            bool saved = file.SetInGame(name, value);
            foreach (string line in file.DrainLog())
                log(line);
            return saved;
        }

        /// <summary>
        /// Loading failed as a whole: the values in force are unknown and may be looser than the player's, so
        /// automatic smithing pauses. Returns the chat line about it.
        /// </summary>
        public static string LoadFailed()
        {
            SmithingSuiteConfig.AutomationPaused = true;
            return SettingsReport.LoadFailedNotice;
        }

        /// <summary>
        /// Called once after loading; later changes come through the slider and the wait menu. Takes the loader's log
        /// with it (<see cref="SettingsReport.LogLines"/>) and pauses automatic smithing for this session when a file
        /// could not be read or a value that protects materials was rejected.
        /// </summary>
        public static SettingsReport Apply(UserConfigFile file)
        {
            SmithingSuiteConfig.RefineBalanced = file.GetBool("RefineBalanced");
            SmithingSuiteConfig.TargetBarsPerTier = file.GetInt("TargetBarsPerTier");
            SmithingSuiteConfig.TierCurvePercent = file.GetInt("TierCurvePercent");
            SmithingSuiteConfig.CharcoalReserve = file.GetInt("CharcoalReserve");
            SmithingSuiteConfig.HardwoodReserve = file.GetInt("HardwoodReserve");
            SmithingSuiteConfig.OreReserve = file.GetInt("OreReserve");
            SmithingSuiteConfig.TravelStaminaMultiplier = (float)file.GetNumber("TravelStaminaMultiplier");
            SmithingSuiteConfig.WaitSmithingKeepStamina = file.GetInt("WaitSmithingKeepStamina");
            SmithingSuiteConfig.HoldEnterRepeat = file.GetBool("HoldEnterRepeat");
            SmithingSuiteConfig.AdvisorFrameBudgetMs = file.GetInt("AdvisorFrameBudgetMs");
            SmithingSuiteConfig.VerboseLogging = file.GetBool("VerboseLogging");
            SmithingSuiteConfig.ProofLog = file.GetBool("ProofLog");

            ScoreWeights.OnFootEffectiveDamageWeight = (float)file.GetNumber("OnFootEffectiveDamageWeight");
            ScoreWeights.OnFootAttackSpeedWeight = (float)file.GetNumber("OnFootAttackSpeedWeight");
            ScoreWeights.OnFootReachWeight = (float)file.GetNumber("OnFootReachWeight");
            ScoreWeights.OnFootHandlingWeight = (float)file.GetNumber("OnFootHandlingWeight");
            ScoreWeights.MountedEffectiveDamageWeight = (float)file.GetNumber("MountedEffectiveDamageWeight");
            ScoreWeights.MountedAttackSpeedWeight = (float)file.GetNumber("MountedAttackSpeedWeight");
            ScoreWeights.MountedReachWeight = (float)file.GetNumber("MountedReachWeight");
            ScoreWeights.MountedHandlingWeight = (float)file.GetNumber("MountedHandlingWeight");

            SmithingSuiteConfig.SmeltStaminaSharePercent = file.GetInt(SmeltShare);
            SmithingSuiteConfig.WaitSmithingEnabled = file.GetBool(WaitSmithing);
            SmithingSuiteConfig.WaitSmithingAlsoSmelt = file.GetBool(WaitAlsoSmelt);
            SmithingSuiteConfig.AdvisorOnlyCraftable = file.GetBool(AdvisorOnlyCraftable);

            SettingsReport report = SettingsReport.Read(file.DrainLog());
            SmithingSuiteConfig.AutomationPaused = file.BrokenFile != null || report.ProtectiveValueInvalid;
            return report;
        }
    }
}
