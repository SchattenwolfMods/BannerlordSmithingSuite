using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;
using SmithingSuite.Logic;

namespace SmithingSuite
{
    /// <summary>
    /// The mod options page (MCM): only the two settings a player changes in the game. Everything else is in
    /// <c>Configs\SchattenwolfMods\SmithingSuite.json</c> (see <see cref="Config.SmithingSuiteUserSettings"/>).
    /// <see cref="Apply"/> bridges both into <see cref="SmithingSuiteConfig"/> on each use, so a value changed
    /// mid-session takes effect on the next run without a restart.
    /// </summary>
    public sealed class SmithingSuiteMcmSettings : AttributeGlobalSettings<SmithingSuiteMcmSettings>
    {
        public override string Id => "SmithingSuite_v1";

        public override string DisplayName => "Smithing Suite";

        public override string FolderName => "SmithingSuite";

        public override string FormatType => "json2";

        // Localised (code review / packaging pass): decompiling MCMv5.dll and
        // Bannerlord.MBOptionScreen.dll (MCM.UI.GUI.ViewModels.SettingsPropertyVM.RefreshValues /
        // .HintText, MCM.Abstractions.SettingsPropertyGroupDefinition.GroupName) proved that MCM v5
        // wraps every SettingProperty* DisplayName/HintText and SettingPropertyGroup name in a real
        // TaleWorlds.Localization.TextObject before display - so a "{=id}Fallback" marker here DOES
        // resolve, unlike the plain house precedent (AutoTrader/CompanionSuite) assumed. The single
        // exception is AttributeGlobalSettings.DisplayName itself (the mod's page title, below) -
        // MCM.UI.GUI.ViewModels.SettingsVM.RefreshValues assigns that one directly from the raw
        // string with no TextObject wrapping, so it must stay a plain literal.
        private const string GeneralGroup = "{=SmithingSuite_Mcm_Group_General}General";

        [SettingPropertyInteger("{=SmithingSuite_Mcm_MaxSmeltValue_Name}Max Smelt Value", 0, 100000, "0", Order = 0, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_MaxSmeltValue_Hint}The mod keeps a weapon from smelting only if it is worth more than this value (base value; your own work counts like loot), is locked or unticked in the Smithy overview, or is one merchants never sell. Everything else may be smelted, which cannot be undone. A normal click is unchanged. 0 = no value limit. More settings: Configs/SchattenwolfMods/SmithingSuite.json in your Bannerlord documents folder.")]
        [SettingPropertyGroup(GeneralGroup, GroupOrder = 0)]
        public int MaxSmeltValue { get; set; } = SmeltGuardRules.DefaultMaxSmeltValue;

        [SettingPropertyBool("{=SmithingSuite_Mcm_TravelStaminaEnabled_Name}Recover Stamina While Travelling", Order = 1, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_TravelStaminaEnabled_Hint}This is an addition of this mod: vanilla only recovers crafting stamina inside settlements. " +
                "When enabled (the default), heroes in your own party also recover it while travelling between settlements. Never affects AI-controlled parties. " +
                "Turn it off, or lower TravelStaminaMultiplier in the settings file, to make smithing cost more effective stamina. " +
                "In test runs about 70 % of the stamina spent on smithing came back while travelling.")]
        [SettingPropertyGroup(GeneralGroup, GroupOrder = 1)]
        public bool TravelStaminaEnabled { get; set; } = true;

        public static void Apply()
        {
            SmithingSuiteMcmSettings s = Instance;
            if (s == null)
            {
                return;
            }

            SmithingSuiteConfig.MaxSmeltValue = s.MaxSmeltValue;
            SmithingSuiteConfig.TravelStaminaEnabled = s.TravelStaminaEnabled;
        }
    }
}
