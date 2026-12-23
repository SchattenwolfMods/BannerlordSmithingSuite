using MCM.Abstractions.Attributes;
using MCM.Abstractions.Attributes.v2;
using MCM.Abstractions.Base.Global;
using MCM.Common;
using SmithingSuite.Advisor;
using SmithingSuite.Logic;

namespace SmithingSuite
{
    /// <summary>
    /// Mod Configuration Menu (MCM) settings page for Smithing Suite - the single configuration
    /// surface (workspace convention: no bespoke settings UI). Mirrors the AutoTrader pattern
    /// (<c>AutoTraderMcmSettings</c>): this is the user-facing model, <see cref="SmithingSuiteConfig"/>
    /// and <see cref="ScoreWeights"/>'s static defaults stay the internal effective configuration
    /// the mod's logic reads, and <see cref="Apply"/> translates between them - bridged on each use
    /// rather than cached, exactly like the AutoTrader does, so a value changed mid-session takes
    /// effect on the next run without a restart (SPEC-SLICE6.md AC10).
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
        private const string ProductionGroup = "{=SmithingSuite_Mcm_Group_Production}Production";
        private const string TravelGroup = "{=SmithingSuite_Mcm_Group_Travel}Travel";
        private const string AdvisorGroup = "{=SmithingSuite_Mcm_Group_Advisor}Advisor";
        private const string WaitGroup = "{=SmithingSuite_Mcm_Group_Wait}Smithing while waiting";

        // Shared by every one of the eight weight sliders below: no public source quantifies the
        // damage/speed/reach/handling trade-off for Bannerlord's combat (see ScoreWeights' own
        // doc and SPEC-SLICE4-5.md, "Honest limitation, carried from research"). Effective damage
        // itself IS engine truth either way; only the blend between the four axes is opinion.
        private const string WeightOpinionNote = " A tuning value, not a game rule.";

        // --- General --------------------------------------------------------

        [SettingPropertyBool("{=SmithingSuite_Mcm_VerboseLogging_Name}Verbose Logging", Order = 0, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_VerboseLogging_Hint}Writes a detailed log to Documents. Enable before reporting a bug.")]
        [SettingPropertyGroup(GeneralGroup, GroupOrder = 0)]
        public bool VerboseLogging { get; set; } = false;

        [SettingPropertyBool("{=SmithingSuite_Mcm_ProofLog_Name}Proof log", Order = 1, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_ProofLog_Hint}Writes a short log of what the mod decided and did (runs, results, clicks) to Documents. Attach it to a bug report.")]
        [SettingPropertyGroup(GeneralGroup, GroupOrder = 0)]
        public bool ProofLog { get; set; } = Logic.BuildDefaults.ProofLogDefault;

        [SettingPropertyBool("{=SmithingSuite_Mcm_LogToScreen_Name}Log to Screen", Order = 2, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_LogToScreen_Hint}Also posts short phase messages to the in-game message log, in addition to the summary shown after every use.")]
        [SettingPropertyGroup(GeneralGroup, GroupOrder = 0)]
        public bool LogToScreen { get; set; } = false;

        [SettingPropertyBool("{=SmithingSuite_Mcm_HoldEnter_Name}Hold Enter to repeat", Order = 3, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_HoldEnter_Hint}On the smithing screen, holding Enter keeps smelting, refining or crafting (about 3 per second) " +
                "until you let go or it is no longer possible. Crafting asks once per session. Off: Enter works as in the base game.")]
        [SettingPropertyGroup(GeneralGroup, GroupOrder = 0)]
        public bool HoldEnterRepeat { get; set; } = true;

        // --- Production -------------------------------------------------------

        [SettingPropertyInteger("{=SmithingSuite_Mcm_SmeltStaminaShare_Name}Smelt Stamina Share", 0, 100, "0", Order = 0, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_SmeltStaminaShare_Hint}The share of each smith's crafting stamina spent on smelting first; the remainder goes to refining, and stamina left after refining is used for more smelting. 0 turns smelting off.")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public int SmeltStaminaSharePercent { get; set; } = 50;

        // The entries are in SmeltQualityProtection order: MCM stores the position. MCM localises each string itself.
        [SettingPropertyDropdown("{=SmithingSuite_Mcm_ProtectQuality_Name}Protect from smelting by quality", Order = 1, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_ProtectQuality_Hint}Weapons of the chosen quality or better are never smelted by the mod (automatic smithing, Shift/Ctrl, holding Enter); a normal click is unchanged. Smelting cannot be undone.")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public Dropdown<string> ProtectFromQuality { get; set; } = new Dropdown<string>(new[]
        {
            "{=SmithingSuite_Mcm_ProtectQuality_Fine}Fine or better",
            "{=SmithingSuite_Mcm_ProtectQuality_Masterwork}Masterwork or better",
            "{=SmithingSuite_Mcm_ProtectQuality_Legendary}Legendary only",
            "{=SmithingSuite_Mcm_ProtectQuality_None}None (quality does not protect)"
        }, (int)SmeltGuardRules.DefaultQualityProtection);

        [SettingPropertyBool("{=SmithingSuite_Mcm_KeepCrafted_Name}Keep my own crafted weapons", Order = 2, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_KeepCrafted_Hint}On: the mod never smelts weapons you smithed yourself. Off: they are treated like other weapons (locks, the quality option and the value cap still apply).")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public bool KeepCraftedWeapons { get; set; } = true;

        // 100000 is far above any vanilla weapon's base value, so the slider can express "only
        // protect the truly expensive pieces" without capping a real use; 0 = off is the default.
        [SettingPropertyInteger("{=SmithingSuite_Mcm_MaxSmeltValue_Name}Max Smelt Value", 0, 100000, "0", Order = 3, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_MaxSmeltValue_Hint}Locked items and items merchants do not sell are never smelted by the mod; the two options above decide about quality and your own weapons. " +
                "This adds a value cap: items worth this much or more are kept too. 0 turns the cap off.")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public int MaxSmeltValue { get; set; } = 0;

        [SettingPropertyBool("{=SmithingSuite_Mcm_RefineBalanced_Name}Balanced Refining", Order = 4, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_RefineBalanced_Hint}On: refining raises the lowest iron tier below its target first, so every tier is stocked for crafting. " +
                "Off: refining always makes the highest tier it can first.")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public bool RefineBalanced { get; set; } = true;

        [SettingPropertyInteger("{=SmithingSuite_Mcm_TargetBarsPerTier_Name}Target Bars per Tier", 0, 100, "0", Order = 5, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_TargetBarsPerTier_Hint}With Balanced Refining: how many bars of each iron tier (Crude Iron to Thamaskene Steel) refining aims for. " +
                "Once every tier has this many, the surplus goes to the tier with the fewest bars (relative to its target), never taking a tier below the target.")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public int TargetBarsPerTier { get; set; } = 10;

        [SettingPropertyInteger("{=SmithingSuite_Mcm_TierCurve_Name}Tier Curve (% of lower tier)", 10, 100, "0", Order = 6, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_TierCurve_Hint}With Balanced Refining: each tier's target is this percent of the tier below it. 100 keeps every tier at the same target. " +
                "Example with 10 target bars and 70: 10, 7, 5, 3, 2, 2 bars from Crude Iron up to Thamaskene Steel.")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public int TierCurvePercent { get; set; } = 100;

        [SettingPropertyInteger("{=SmithingSuite_Mcm_CharcoalReserve_Name}Charcoal Reserve", 0, 50, "0", Order = 7, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_CharcoalReserve_Hint}Charcoal that automatic smelting and refining always leave in stock, so you can still craft. " +
                "Hardwood is refined into charcoal up to this amount first. 0 makes charcoal only when a step needs it.")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public int CharcoalReserve { get; set; } = 5;

        [SettingPropertyInteger("{=SmithingSuite_Mcm_HardwoodReserve_Name}Hardwood Reserve", 0, 200, "0", Order = 8, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_HardwoodReserve_Hint}Hardwood that automatic smelting and refining, and bulk refining (Shift, Ctrl, holding Enter), never turn into charcoal, " +
                "so you keep it for crafting. It wins over the charcoal reserve: charcoal is only made from the Hardwood above this amount. 0 keeps nothing back.")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public int HardwoodReserve { get; set; } = 0;

        [SettingPropertyInteger("{=SmithingSuite_Mcm_OreReserve_Name}Ore Reserve", 0, 200, "0", Order = 9, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_OreReserve_Hint}Iron ore that automatic smithing (Auto key, smithing while waiting, bulk refining) never turns into bars, " +
                "so you keep it for crafting. 0 keeps nothing back.")]
        [SettingPropertyGroup(ProductionGroup, GroupOrder = 1)]
        public int OreReserve { get; set; } = 0;

        // --- Travel -------------------------------------------------------

        [SettingPropertyBool("{=SmithingSuite_Mcm_TravelStaminaEnabled_Name}Recover Stamina While Travelling", Order = 0, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_TravelStaminaEnabled_Hint}This is an addition of this mod: vanilla only recovers crafting stamina inside settlements. " +
                "When enabled (the default), heroes in your own party also recover it while travelling between settlements. Never affects AI-controlled parties. " +
                "Turn it off, or lower the Travel Recovery Rate, to make smithing cost more effective stamina. " +
                "In test runs about 70 % of the stamina spent on smithing came back while travelling.")]
        [SettingPropertyGroup(TravelGroup, GroupOrder = 2)]
        public bool TravelStaminaEnabled { get; set; } = true;

        [SettingPropertyFloatingInteger("{=SmithingSuite_Mcm_TravelStaminaMultiplier_Name}Travel Recovery Rate", 0.0f, 2.0f, "0.00", Order = 1, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_TravelStaminaMultiplier_Hint}Multiplier on the recovery rate while travelling, a mod addition (vanilla recovers only in settlements). " +
                "1.0 (the default) means travelling recovers crafting stamina at exactly the same rate as resting in a settlement. " +
                "Lower it, or turn travel recovery off, to make smithing cost more effective stamina. " +
                "In test runs about 70 % of the stamina spent on smithing came back while travelling.")]
        [SettingPropertyGroup(TravelGroup, GroupOrder = 2)]
        public float TravelStaminaMultiplier { get; set; } = 1.0f;

        // --- Advisor -------------------------------------------------------

        [SettingPropertyInteger("{=SmithingSuite_Mcm_AdvisorEvaluationBudget_Name}Evaluation Budget", 100, 2000, "0", Order = 0, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_AdvisorEvaluationBudget_Hint}Soft cap on how many candidate weapon designs the advisor evaluates per search. Higher " +
                "values can find a marginally better design at the cost of a longer search.")]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public int AdvisorEvaluationBudget { get; set; } = 500;

        [SettingPropertyInteger("{=SmithingSuite_Mcm_AdvisorTimeBudget_Name}Search Time Budget", 10, 500, "0", Order = 1, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_AdvisorTimeBudget_Hint}Hard wall-clock cap, in milliseconds, on one 'Suggest best' search. When it trips, the " +
                "search stops immediately and returns the best design found so far.")]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public int AdvisorTimeBudgetMs { get; set; } = 50;

        [SettingPropertyFloatingInteger("{=SmithingSuite_Mcm_OnFootDamageWeight_Name}On Foot Damage Weight", 0.0f, 3.0f, "0.00", Order = 2, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_OnFootDamageWeight_Hint}How much a design's effective damage counts towards its on-foot score." + WeightOpinionNote)]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public float OnFootEffectiveDamageWeight { get; set; } = 1.0f;

        [SettingPropertyFloatingInteger("{=SmithingSuite_Mcm_OnFootAttackSpeedWeight_Name}On Foot Attack Speed Weight", 0.0f, 3.0f, "0.00", Order = 3, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_OnFootAttackSpeedWeight_Hint}How much attack speed counts towards the on-foot score." + WeightOpinionNote)]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public float OnFootAttackSpeedWeight { get; set; } = 1.0f;

        [SettingPropertyFloatingInteger("{=SmithingSuite_Mcm_OnFootReachWeight_Name}On Foot Reach Weight", 0.0f, 3.0f, "0.00", Order = 4, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_OnFootReachWeight_Hint}How much reach counts towards the on-foot score." + WeightOpinionNote)]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public float OnFootReachWeight { get; set; } = 0.2f;

        [SettingPropertyFloatingInteger("{=SmithingSuite_Mcm_OnFootHandlingWeight_Name}On Foot Handling Weight", 0.0f, 3.0f, "0.00", Order = 5, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_OnFootHandlingWeight_Hint}How much handling counts towards the on-foot score." + WeightOpinionNote)]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public float OnFootHandlingWeight { get; set; } = 0.5f;

        [SettingPropertyFloatingInteger("{=SmithingSuite_Mcm_MountedDamageWeight_Name}Mounted Damage Weight", 0.0f, 3.0f, "0.00", Order = 6, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_MountedDamageWeight_Hint}How much a design's effective damage counts towards its mounted score." + WeightOpinionNote)]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public float MountedEffectiveDamageWeight { get; set; } = 1.0f;

        [SettingPropertyFloatingInteger("{=SmithingSuite_Mcm_MountedAttackSpeedWeight_Name}Mounted Attack Speed Weight", 0.0f, 3.0f, "0.00", Order = 7, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_MountedAttackSpeedWeight_Hint}How much attack speed counts towards the mounted score." + WeightOpinionNote)]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public float MountedAttackSpeedWeight { get; set; } = 0.4f;

        [SettingPropertyFloatingInteger("{=SmithingSuite_Mcm_MountedReachWeight_Name}Mounted Reach Weight", 0.0f, 3.0f, "0.00", Order = 8, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_MountedReachWeight_Hint}How much reach counts towards the mounted score." + WeightOpinionNote)]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public float MountedReachWeight { get; set; } = 1.2f;

        [SettingPropertyFloatingInteger("{=SmithingSuite_Mcm_MountedHandlingWeight_Name}Mounted Handling Weight", 0.0f, 3.0f, "0.00", Order = 9, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_MountedHandlingWeight_Hint}How much handling counts towards the mounted score." + WeightOpinionNote)]
        [SettingPropertyGroup(AdvisorGroup, GroupOrder = 3)]
        public float MountedHandlingWeight { get; set; } = 0.3f;

        // --- Smithing while waiting ----------------------------------------

        [SettingPropertyBool("{=SmithingSuite_Mcm_WaitSmithingEnabled_Name}Smith While Waiting", Order = 0, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_WaitSmithingEnabled_Hint}While you wait in a town, the smiths in your party refine automatically with their stamina every hour, " +
                "using the same plan as the Auto key. Towns only. Off by default.")]
        [SettingPropertyGroup(WaitGroup, GroupOrder = 4)]
        public bool WaitSmithingEnabled { get; set; } = false;

        [SettingPropertyBool("{=SmithingSuite_Mcm_WaitSmithingAlsoSmelt_Name}Also Smelt While Waiting", Order = 1, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_WaitSmithingAlsoSmelt_Hint}Smelting cannot be undone: the weapons are destroyed for their materials. " +
                "On: the wait run also smelts weapons, using the Auto key's rules and the weapons you left out in the Smithy overview (that list is empty after every load). Off: refine only.")]
        [SettingPropertyGroup(WaitGroup, GroupOrder = 4)]
        public bool WaitSmithingAlsoSmelt { get; set; } = false;

        [SettingPropertyInteger("{=SmithingSuite_Mcm_WaitSmithingKeepStamina_Name}Keep Stamina for Manual Smithing", 0, 100, "0", Order = 2, RequireRestart = false,
            HintText = "{=SmithingSuite_Mcm_WaitSmithingKeepStamina_Hint}Crafting stamina each smith keeps back while waiting, so you can still smith by hand afterwards. 0 lets the wait run use all of it.")]
        [SettingPropertyGroup(WaitGroup, GroupOrder = 4)]
        public int WaitSmithingKeepStamina { get; set; } = 0;

        /// <summary>
        /// Translates this page into the effective configuration the mod's logic reads
        /// (<see cref="SmithingSuiteConfig"/> and <see cref="ScoreWeights"/>' static defaults).
        /// Safe no-op when MCM has not registered the settings yet, so the mod still works with
        /// MCM absent - same contract as <c>AutoTraderMcmSettings.Apply()</c>.
        /// </summary>
        public static void Apply()
        {
            SmithingSuiteMcmSettings s = Instance;
            if (s == null)
            {
                return;
            }

            SmithingSuiteConfig.VerboseLogging = s.VerboseLogging;
            SmithingSuiteConfig.ProofLog = s.ProofLog;
            SmithingSuiteConfig.LogToScreen = s.LogToScreen;
            SmithingSuiteConfig.HoldEnterRepeat = s.HoldEnterRepeat;

            SmithingSuiteConfig.SmeltStaminaSharePercent = s.SmeltStaminaSharePercent;
            SmithingSuiteConfig.MaxSmeltValue = s.MaxSmeltValue;
            SmithingSuiteConfig.ProtectFromQuality = (SmeltQualityProtection)s.ProtectFromQuality.SelectedIndex;
            SmithingSuiteConfig.KeepCraftedWeapons = s.KeepCraftedWeapons;
            SmithingSuiteConfig.RefineBalanced = s.RefineBalanced;
            SmithingSuiteConfig.TargetBarsPerTier = s.TargetBarsPerTier;
            SmithingSuiteConfig.CharcoalReserve = s.CharcoalReserve;
            SmithingSuiteConfig.TierCurvePercent = s.TierCurvePercent;
            SmithingSuiteConfig.HardwoodReserve = s.HardwoodReserve;
            SmithingSuiteConfig.OreReserve = s.OreReserve;

            SmithingSuiteConfig.WaitSmithingEnabled = s.WaitSmithingEnabled;
            SmithingSuiteConfig.WaitSmithingAlsoSmelt = s.WaitSmithingAlsoSmelt;
            SmithingSuiteConfig.WaitSmithingKeepStamina = s.WaitSmithingKeepStamina;

            SmithingSuiteConfig.TravelStaminaEnabled = s.TravelStaminaEnabled;
            SmithingSuiteConfig.TravelStaminaMultiplier = s.TravelStaminaMultiplier;

            SmithingSuiteConfig.AdvisorEvaluationBudget = s.AdvisorEvaluationBudget;
            SmithingSuiteConfig.AdvisorTimeBudgetMs = s.AdvisorTimeBudgetMs;

            ScoreWeights.OnFootEffectiveDamageWeight = s.OnFootEffectiveDamageWeight;
            ScoreWeights.OnFootAttackSpeedWeight = s.OnFootAttackSpeedWeight;
            ScoreWeights.OnFootReachWeight = s.OnFootReachWeight;
            ScoreWeights.OnFootHandlingWeight = s.OnFootHandlingWeight;

            ScoreWeights.MountedEffectiveDamageWeight = s.MountedEffectiveDamageWeight;
            ScoreWeights.MountedAttackSpeedWeight = s.MountedAttackSpeedWeight;
            ScoreWeights.MountedReachWeight = s.MountedReachWeight;
            ScoreWeights.MountedHandlingWeight = s.MountedHandlingWeight;
        }
    }
}
