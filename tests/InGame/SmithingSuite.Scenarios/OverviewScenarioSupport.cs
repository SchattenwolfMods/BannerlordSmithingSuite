using System.Collections.Generic;
using System.Linq;
using MCM.Abstractions;
using SmithingSuite.Integration;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Deterministic setup shared by the Slice 8 scenarios (SM-6 window and stale plan): same
    /// recipe as SM-1 - stashed smithing inputs, a stack of one ordinary weapon plus wood and ore,
    /// the main hero as the only smith at full stamina, smelt share 50 %, value limit 0. Restore
    /// puts roster, stamina of every smith and the MCM values back; each step on its own.
    /// </summary>
    internal sealed class OverviewFixture
    {
        public const string WeaponItemId = "peasant_maul_t1_2";
        public const int WeaponCount = 12;
        public const int IronOreCount = 2;
        public const int HardWoodCount = 2 * (WeaponCount + IronOreCount);
        private const int SmeltSharePercent = 50;

        public Hero Hero { get; private set; }
        public ItemObject Weapon { get; private set; }
        public ItemRoster Roster { get; private set; }
        public SmithingSuiteMcmSettings Settings { get; private set; }
        public ICraftingCampaignBehavior Crafting { get; private set; }
        public SmithingModel SmithingModel { get; private set; }
        public SmithingInputStash Stash { get; private set; }

        private SoloSmithStamina _stamina;
        private int _shareBefore;
        private int _maxValueBefore;
        private bool _applied;
        private RefinePolicyPin _refinePin;
        private SmeltProtectionPin _smeltPin;

        /// <summary>Checks the preconditions and stashes the roster. False = a check failed, the caller must yield break (after Restore).</summary>
        public bool Begin(IScenarioContext ctx)
        {
            Hero = Hero.MainHero;
            Weapon = MBObjectManager.Instance.GetObject<ItemObject>(WeaponItemId);
            bool hasDesign = Weapon != null && Weapon.WeaponDesign != null;
            ctx.Check("setup.weapon", hasDesign, WeaponItemId + " exists with a WeaponDesign",
                Weapon == null ? "item not found" : (hasDesign ? "ok" : "no WeaponDesign"));
            if (!hasDesign)
            {
                return false;
            }

            bool locked = SmeltScenarioSupport.GetLockedKeys().Contains(SmeltScenarioSupport.LockKey(Weapon, null));
            ctx.Check("setup.weapon.unlocked", !locked, WeaponItemId + " is not locked in the save", locked ? "locked" : "ok");
            if (locked)
            {
                return false;
            }

            SmithingSession.Reset();
            Settings = SmithingSuiteMcmSettings.Instance;
            ctx.Check("setup.mcm", Settings != null, "SmithingSuiteMcmSettings.Instance != null", Settings != null ? "ok" : "null");
            Crafting = Campaign.Current.GetCampaignBehavior<ICraftingCampaignBehavior>();
            ctx.Check("setup.crafting", Crafting != null, "ICraftingCampaignBehavior registered", Crafting != null ? "ok" : "null");
            SmithingModel = Campaign.Current.Models.SmithingModel;
            ctx.Check("setup.smithing-model", SmithingModel != null, "Models.SmithingModel != null", SmithingModel != null ? "ok" : "null");
            if (Settings == null || Crafting == null || SmithingModel == null)
            {
                return false;
            }

            Roster = MobileParty.MainParty.ItemRoster;
            _shareBefore = Settings.SmeltStaminaSharePercent;
            _maxValueBefore = Settings.MaxSmeltValue;
            _stamina = new SoloSmithStamina(Crafting, SmeltScenarioSupport.GetSmiths());
            Stash = new SmithingInputStash(Roster, SmeltScenarioSupport.GetCraftingMaterials(SmithingModel));
            ctx.Log("stashed " + Stash.StashedCount + " smeltable weapons and crafting materials");
            ctx.Check("setup.empty", Stash.CountLeft() == 0, "0 smithing inputs left", Stash.CountLeft().ToString());
            if (Stash.CountLeft() != 0)
            {
                return false;
            }

            _stamina.Apply(Hero);
            Settings.SmeltStaminaSharePercent = SmeltSharePercent;
            Settings.MaxSmeltValue = 0;
            // Slice 15: the scenarios using this fixture were written for highest-tier refining without a reserve.
            _refinePin = new RefinePolicyPin(Settings);
            _refinePin.Pin();
            // Their Fine stacks must stay: protect from Fine, whatever the mod's default is.
            _smeltPin = new SmeltProtectionPin(Settings);
            _smeltPin.Pin();
            SmithingSuiteMcmSettings.Apply();
            _applied = true;
            return true;
        }

        /// <summary>Puts weapons, wood and ore in. Call on the empty roster.</summary>
        public void AddInputs()
        {
            Roster.AddToCounts(Weapon, WeaponCount);
            Roster.AddToCounts(DefaultItems.HardWood, HardWoodCount);
            Roster.AddToCounts(DefaultItems.IronOre, IronOreCount);
        }

        /// <summary>Main hero back to full stamina (a scenario part that executed a plan spent some).</summary>
        public void RefillStamina()
        {
            _stamina.Apply(Hero);
        }

        /// <summary>The state a closing window or a stale run must leave alone: every roster stack (item, modifier, amount) and every smith's stamina.</summary>
        public string Snapshot()
        {
            var parts = new List<string>();
            for (int i = 0; i < Roster.Count; i++)
            {
                ItemRosterElement element = Roster[i];
                parts.Add(element.EquipmentElement.Item?.StringId + "/" + element.EquipmentElement.ItemModifier?.StringId + "=" + element.Amount);
            }

            parts.Sort(System.StringComparer.Ordinal);
            var stamina = new List<string>();
            foreach (Hero smith in SmeltScenarioSupport.GetSmiths())
            {
                stamina.Add(smith.StringId + ":" + Crafting.GetHeroCraftingStamina(smith));
            }

            stamina.Sort(System.StringComparer.Ordinal);
            return "roster{" + string.Join(",", parts) + "} stamina{" + string.Join(",", stamina) + "}";
        }

        public void Restore(IScenarioContext ctx)
        {
            SmeltScenarioSupport.RestoreStep(ctx, "session", SmithingSession.Reset);

            if (Stash != null)
            {
                SmeltScenarioSupport.RestoreStep(ctx, "roster", Stash.Restore);
            }

            if (_stamina != null)
            {
                SmeltScenarioSupport.RestoreStep(ctx, "stamina", _stamina.Restore);
            }

            if (_applied)
            {
                SmeltScenarioSupport.RestoreStep(ctx, "mcm", () =>
                {
                    // The window's slider saves the MCM page when it closes with a moved value: if the share differs from the one
                    // the scenario started with, the saved file is stale too, so it is written again with the starting value.
                    bool shareDiffers = Settings.SmeltStaminaSharePercent != _shareBefore;
                    Settings.SmeltStaminaSharePercent = _shareBefore;
                    Settings.MaxSmeltValue = _maxValueBefore;
                    _refinePin.Restore();
                    _smeltPin.Restore();
                    SmithingSuiteMcmSettings.Apply();
                    if (shareDiffers)
                    {
                        BaseSettingsProvider.Instance?.SaveSettings(Settings);
                    }
                });
            }
        }
    }
}
