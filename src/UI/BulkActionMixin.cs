using System;
using System.Collections.Generic;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.Refinement;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.Smelting;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace SmithingSuite.UI
{
    /// <summary>
    /// Shift / Ctrl on the main action button of the Smelt and Refine tabs (Slice 16, SPEC-SLICE16-BULK-INPUT.md). A
    /// UIExtenderEx mixin on <see cref="CraftingVM"/> plus two prefab patches (<see cref="BulkMainActionButtonPrefab"/>
    /// swaps the button's <c>Command.Click</c> to <see cref="ExecuteMainActionBulk"/>, <see cref="BulkHintPrefab"/> adds the
    /// tooltip). No Harmony: the click command is the only hook needed.
    ///
    /// A plain click (or any other tab) calls vanilla <c>ExecuteMainAction</c> unchanged. With Shift (up to 5) or Ctrl (as
    /// long as possible) the same vanilla path runs repeatedly - <c>SmeltingVM.TrySmeltingSelectedItems</c> /
    /// <c>RefinementVM.ExecuteSelectedRefinement</c> - with every step checked first (<see cref="BulkRepeat"/>). Fail-safe
    /// like the other mixins: any exception is logged and the screen keeps working.
    /// </summary>
    [ViewModelMixin]
    public sealed class BulkActionMixin : BaseViewModelMixin<CraftingVM>
    {
        // The internal steppers and helpers below are shared with hold Enter (Slice 18, HoldEnterController).

        /// <summary>The command the patched main button binds; the prefab patch and this class share it (guarded by a test).</summary>
        public const string MainActionCommand = "ExecuteMainActionBulk";
        private const int CharcoalOrdinal = (int)CraftingMaterials.Charcoal;

        private BasicTooltipViewModel _bulkActionHint;

        public BulkActionMixin(CraftingVM vm) : base(vm)
        {
            string hint = new TextObject("{=SmithingSuite_Bulk_Hint}Shift: up to 5x - Ctrl: as many as possible", null).ToString();
            // Empty text shows no tooltip (BasicTooltipViewModel.ExecuteBeginHint), so the Forging tab stays hint-free.
            _bulkActionHint = new BasicTooltipViewModel(() => IsBulkTab() ? hint : string.Empty);
        }

        [DataSourceProperty]
        public BasicTooltipViewModel BulkActionHint
        {
            get { return _bulkActionHint; }
            set
            {
                if (value != _bulkActionHint)
                {
                    _bulkActionHint = value;
                    OnPropertyChanged();
                }
            }
        }

        private bool IsBulkTab()
        {
            CraftingVM vm = ViewModel;
            return vm != null && (vm.IsInSmeltingMode || vm.IsInRefinementMode);
        }

        /// <summary>
        /// The main button's click. [DataSourceMethod] is what registers it as a command on CraftingVM (see
        /// CraftingOverviewMixin.ExecuteOpenSmithyOverview).
        /// </summary>
        [DataSourceMethod]
        public void ExecuteMainActionBulk()
        {
            CraftingVM vm = ViewModel;
            if (vm == null)
            {
                return;
            }

            BulkModifier modifier = BulkModifier.None;
            try
            {
                modifier = IsBulkTab() ? ModifierKeys.Read() : BulkModifier.None;
            }
            catch (Exception ex)
            {
                SmithingLog.Error("BulkActionMixin: reading the modifier keys failed, acting as a plain click - " + ex);
            }

            if (modifier == BulkModifier.None)
            {
                vm.ExecuteMainAction();
                return;
            }

            try
            {
                Hero hero = vm.CurrentCraftingHero == null ? null : vm.CurrentCraftingHero.Hero;
                ICraftingCampaignBehavior behavior = Campaign.Current == null ? null : Campaign.Current.GetCampaignBehavior<ICraftingCampaignBehavior>();
                if (hero == null || behavior == null || !vm.IsMainActionEnabled)
                {
                    return;
                }

                if (vm.IsInRefinementMode)
                {
                    RunRefine(vm, hero, behavior, modifier);
                }
                else
                {
                    StartSmelt(vm, hero, behavior, modifier);
                }
            }
            catch (Exception ex)
            {
                SmithingLog.Error("BulkActionMixin: bulk action failed - " + ex);
            }
        }

        // ----- refine -----

        private static void RunRefine(CraftingVM vm, Hero hero, ICraftingCampaignBehavior behavior, BulkModifier modifier)
        {
            RefinementActionItemVM action = vm.Refinement.CurrentSelectedAction;
            if (action == null)
            {
                return;
            }

            string recipe = Describe(action.RefineFormula);
            int staminaBefore = behavior.GetHeroCraftingStamina(hero);
            var stepper = new RefineStepper(vm, hero, behavior);
            BulkResult result = new BulkResult(0, BulkStop.Error);
            try
            {
                result = BulkRepeat.Run(modifier, stepper);
            }
            finally
            {
                // Also after an exception: the screen shows what happened and the log says how far it got.
                FinishBulk("refine", recipe, modifier, result.Stop == BulkStop.Error ? new BulkResult(stepper.Done, BulkStop.Error) : result,
                    vm, behavior, hero, staminaBefore);
            }
        }

        private static void FinishBulk(string action, string what, BulkModifier modifier, BulkResult result, CraftingVM vm,
            ICraftingCampaignBehavior behavior, Hero hero, int staminaBefore)
        {
            try
            {
                CraftingOverviewMixin.UpdateAll(vm);
            }
            catch (Exception ex)
            {
                SmithingLog.Error("BulkActionMixin: refreshing the crafting screen failed - " + ex);
            }

            ProofLog.Bulk(action, what, modifier, result, staminaBefore, behavior.GetHeroCraftingStamina(hero));
            if (BulkRepeat.TellsThePlayer(result.Stop))
            {
                ShowStopMessage(result.Stop);
            }
        }

        /// <summary>Only for the stops <see cref="BulkRepeat.TellsThePlayer"/> names.</summary>
        internal static void ShowStopMessage(BulkStop stop)
        {
            TextObject text = stop == BulkStop.Stamina
                ? new TextObject("{=SmithingSuite_Bulk_StoppedStamina}Stopped: the smith is out of stamina.", null)
                : stop == BulkStop.Materials
                ? new TextObject("{=SmithingSuite_Bulk_StoppedMaterials}Stopped: not enough materials.", null)
                : stop == BulkStop.ReserveOre
                ? new TextObject("{=SmithingSuite_Bulk_StoppedReserveOre}Stopped: keeping {RESERVE} iron ore (mod option Ore Reserve).", null)
                    .SetTextVariable("RESERVE", BulkOreReserve.Current())
                : stop == BulkStop.ReserveWood
                ? new TextObject("{=SmithingSuite_Bulk_StoppedReserveWood}Stopped: keeping {RESERVE} Hardwood (mod option Hardwood Reserve).", null)
                    .SetTextVariable("RESERVE", BulkHardwoodReserve.Current())
                : new TextObject("{=SmithingSuite_Bulk_StoppedReserve}Stopped: keeping {RESERVE} charcoal (mod option Charcoal reserve).", null)
                    .SetTextVariable("RESERVE", BulkCharcoalReserve.Current());
            InformationManager.DisplayMessage(new InformationMessage(text.ToString()));
        }

        private static RefineFormulaSnapshot Snapshot(Crafting.RefiningFormula formula)
        {
            return new RefineFormulaSnapshot(
                0,
                (int)formula.Input1, formula.Input1Count,
                (int)formula.Input2, formula.Input2Count,
                (int)formula.Output, formula.OutputCount,
                (int)formula.Output2, formula.Output2Count);
        }

        internal static string Describe(Crafting.RefiningFormula formula)
        {
            return MaterialNames.Describe(Snapshot(formula));
        }

        internal static int WoodStock()
        {
            ItemObject wood = Campaign.Current.Models.SmithingModel.GetCraftingMaterialItem(CraftingMaterials.Wood);
            return wood == null ? 0 : MobileParty.MainParty.ItemRoster.GetItemNumber(wood);
        }

        internal static int OreStock()
        {
            ItemObject ore = Campaign.Current.Models.SmithingModel.GetCraftingMaterialItem(CraftingMaterials.IronOre);
            return ore == null ? 0 : MobileParty.MainParty.ItemRoster.GetItemNumber(ore);
        }

        internal static int CharcoalStock()
        {
            ItemObject charcoal = Campaign.Current.Models.SmithingModel.GetCraftingMaterialItem(CraftingMaterials.Charcoal);
            return charcoal == null ? 0 : MobileParty.MainParty.ItemRoster.GetItemNumber(charcoal);
        }

        // The model's net charcoal change of one smelt of the item; a short output array means the vanilla -1.
        internal static int SmeltCharcoalDelta(ItemObject item)
        {
            int[] output = Campaign.Current.Models.SmithingModel.GetSmeltingOutputForItem(item);
            return output != null && output.Length > CharcoalOrdinal ? output[CharcoalOrdinal] : SmeltCandidate.VanillaCharcoalDelta;
        }

        internal sealed class RefineStepper : IBulkStepper
        {
            private readonly CraftingVM _vm;
            private readonly Hero _hero;
            private readonly ICraftingCampaignBehavior _behavior;

            public RefineStepper(CraftingVM vm, Hero hero, ICraftingCampaignBehavior behavior)
            {
                _vm = vm;
                _hero = hero;
                _behavior = behavior;
            }

            public BulkStop? WhyBlocked()
            {
                // Vanilla clears the selection once the recipe is no longer possible (materials).
                RefinementActionItemVM action = _vm.Refinement.CurrentSelectedAction;
                if (action == null || !action.IsEnabled)
                {
                    return BulkStop.Materials;
                }

                // Vanilla's rule only (CraftingVM.HaveEnergy): above the floor an action is allowed, the game clamps at 0.
                if (_behavior.GetHeroCraftingStamina(_hero) <= SmithSnapshot.VanillaStaminaFloor)
                {
                    return BulkStop.Stamina;
                }

                if (!_vm.IsMainActionEnabled)
                {
                    return BulkStop.Materials;
                }

                // The Hardwood reserve wins over the charcoal reserve: it is checked first (a step that burns wood makes charcoal).
                RefineFormulaSnapshot snapshot = Snapshot(action.RefineFormula);
                if (!BulkReserve.KeepsReserve(WoodStock(), BulkReserve.WoodDelta(snapshot), BulkHardwoodReserve.Current()))
                {
                    return BulkStop.ReserveWood;
                }

                if (!BulkReserve.KeepsReserve(OreStock(), BulkReserve.OreDelta(snapshot), BulkOreReserve.Current()))
                {
                    return BulkStop.ReserveOre;
                }

                return BulkReserve.KeepsReserve(CharcoalStock(), BulkReserve.CharcoalDelta(snapshot), BulkCharcoalReserve.Current())
                    ? (BulkStop?)null : BulkStop.Reserve;
            }

            public int Done { get; private set; }

            public bool Step()
            {
                RefinementActionItemVM action = _vm.Refinement.CurrentSelectedAction;
                ItemObject output = Campaign.Current.Models.SmithingModel.GetCraftingMaterialItem(action.RefineFormula.Output);
                int stockBefore = output == null ? 0 : MobileParty.MainParty.ItemRoster.GetItemNumber(output);
                int staminaBefore = _behavior.GetHeroCraftingStamina(_hero);

                _vm.Refinement.ExecuteSelectedRefinement(_hero);
                // Vanilla only refreshes the screen when the selection changes; refresh each step so the
                // main-action state, materials bar and stamina the next check reads are current.
                CraftingOverviewMixin.UpdateAll(_vm);

                int stockAfter = output == null ? 0 : MobileParty.MainParty.ItemRoster.GetItemNumber(output);
                bool progressed = stockAfter > stockBefore || _behavior.GetHeroCraftingStamina(_hero) < staminaBefore;
                if (progressed)
                {
                    Done++;
                }

                return progressed;
            }
        }

        // ----- smelt -----

        private void StartSmelt(CraftingVM vm, Hero hero, ICraftingCampaignBehavior behavior, BulkModifier modifier)
        {
            SmeltingItemVM selected = vm.Smelting.CurrentSelectedItem;
            if (selected == null)
            {
                return;
            }

            string kind = selected.EquipmentElement.Item.StringId;
            string kindName = selected.Name;
            List<BulkSmeltStack> eligible = BulkSmeltSelection.Eligible(SnapshotStacks(vm), kind);
            // A protected selection (see SmeltGuard) makes bulk do nothing rather than
            // quietly destroy it or pick another stack (D3); a plain click stays the way to smelt it.
            if (ToStack(selected).IsProtected || eligible.Count == 0)
            {
                InformationManager.DisplayMessage(new InformationMessage(
                    new TextObject(NothingToSmeltText, null).ToString()));
                ProofLog.Bulk("smelt", kindName, modifier, new BulkResult(0, BulkStop.Items), behavior.GetHeroCraftingStamina(hero), behavior.GetHeroCraftingStamina(hero));
                return;
            }

            Action run = () =>
            {
                try
                {
                    RunSmelt(vm, hero, behavior, modifier, kind, kindName);
                }
                catch (Exception ex)
                {
                    SmithingLog.Error("BulkActionMixin: bulk smelt failed - " + ex);
                }
            };

            if (SmithingSession.BulkSmeltConfirmed)
            {
                run();
                return;
            }

            // Once per game session, for Shift as well as Ctrl (D3): smelting destroys the weapons, so the first bulk
            // smelt names what goes. Answering Yes arms the session flag; No leaves it unset and nothing happens.
            int reserveSteps = BulkReserve.StepsAllowed(CharcoalStock(), SmeltCharcoalDelta(selected.EquipmentElement.Item), BulkCharcoalReserve.Current());
            int planned = BulkSmeltSelection.Planned(eligible, modifier, reserveSteps);
            if (planned == 0)
            {
                // The reserve leaves nothing to smelt: no question, only the reason.
                int stamina = behavior.GetHeroCraftingStamina(hero);
                ShowStopMessage(BulkStop.Reserve);
                ProofLog.Bulk("smelt", kindName, modifier, new BulkResult(0, BulkStop.Reserve), stamina, stamina);
                return;
            }

            string text = new TextObject("{=SmithingSuite_Bulk_SmeltAsk}Smelt up to {COUNT} {?(COUNT > 1)}items{?}item{\\?}: {ITEMS}? Locked and protected items are skipped.", null)
                .SetTextVariable("COUNT", planned)
                .SetTextVariable("ITEMS", BulkSmeltSelection.Summary(eligible, planned))
                .ToString();
            string title = new TextObject("{=SmithingSuite_Bulk_SmeltTitle}Smelt several items", null).ToString();
            InformationManager.ShowInquiry(new InquiryData(
                title, text, true, true,
                GameTexts.FindText("str_yes").ToString(), GameTexts.FindText("str_no").ToString(),
                () =>
                {
                    SmithingSession.BulkSmeltConfirmed = true;
                    ProofLog.Event("UI", "button", "MainActionButtonWidget", "result", "bulk smelt confirmed", "planned", planned.ToString());
                    run();
                },
                () => ProofLog.Event("UI", "button", "MainActionButtonWidget", "result", "bulk smelt declined")));
            ProofLog.Event("UI", "button", "MainActionButtonWidget", "result", "bulk smelt confirm shown", "planned", planned.ToString());
        }

        private static void RunSmelt(CraftingVM vm, Hero hero, ICraftingCampaignBehavior behavior, BulkModifier modifier, string kind, string kindName)
        {
            int staminaBefore = behavior.GetHeroCraftingStamina(hero);
            var stepper = new SmeltStepper(vm, hero, behavior, kind);
            BulkResult result = new BulkResult(0, BulkStop.Error);
            try
            {
                result = BulkRepeat.Run(modifier, stepper);
            }
            finally
            {
                FinishBulk("smelt", kindName, modifier, result.Stop == BulkStop.Error ? new BulkResult(stepper.Done, BulkStop.Error) : result,
                    vm, behavior, hero, staminaBefore);
            }
        }

        internal const string NothingToSmeltText = "{=SmithingSuite_Bulk_NothingToSmelt}Nothing to smelt: the selected item is protected " +
            "(locked, unticked in the overview, not sold by merchants, at or above Max Smelt Value, or kept by your mod options: protected quality or your own crafted weapons). A normal click still smelts it.";

        /// <summary>The smelting list as bulk stacks. Locked = the vanilla lock flag or unticked in the overview.</summary>
        internal static List<BulkSmeltStack> SnapshotStacks(CraftingVM vm)
        {
            var stacks = new List<BulkSmeltStack>();
            foreach (SmeltingItemVM item in vm.Smelting.SmeltableItemList)
            {
                stacks.Add(ToStack(item));
            }

            return stacks;
        }

        internal static BulkSmeltStack ToStack(SmeltingItemVM item)
        {
            EquipmentElement element = item.EquipmentElement;
            string key = element.Item.StringId + (element.ItemModifier == null ? string.Empty : element.ItemModifier.StringId);
            SmeltCandidate candidate = SmithingConnector.CreateCandidate(
                new ItemRosterElement(element, item.NumOfItems), key,
                BulkSmeltSelection.IsKeptByPlayer(item.IsLocked, key, SmithingSession.ExcludedStacks), string.Empty, false);
            return new BulkSmeltStack(candidate, item.Name, SmithingBehavior.CreateGuardRules(SmithingSuiteConfig.MaxSmeltValue));
        }

        internal sealed class SmeltStepper : IBulkStepper
        {
            private readonly CraftingVM _vm;
            private readonly Hero _hero;
            private readonly ICraftingCampaignBehavior _behavior;
            private readonly string _kind;

            public SmeltStepper(CraftingVM vm, Hero hero, ICraftingCampaignBehavior behavior, string kind)
            {
                _vm = vm;
                _hero = hero;
                _behavior = behavior;
                _kind = kind;
            }

            public BulkStop? WhyBlocked()
            {
                SmeltingItemVM selected = _vm.Smelting.CurrentSelectedItem;
                // Always the first eligible stack of the kind in list order - exactly the order the confirmation names.
                // Vanilla re-selects after a smelt (maybe another kind, a locked stack, a later stack), so this is re-checked every step.
                BulkSmeltStack next = BulkSmeltSelection.First(SnapshotStacks(_vm), _kind);
                if (next == null)
                {
                    return BulkStop.Items;
                }

                if (selected == null || ToStack(selected).Key != next.Key)
                {
                    SmeltingItemVM target = FindItem(next.Key);
                    if (target == null)
                    {
                        return BulkStop.Items;
                    }

                    target.ExecuteSelection();
                    CraftingOverviewMixin.UpdateAll(_vm);
                    selected = _vm.Smelting.CurrentSelectedItem;
                    if (selected != target)
                    {
                        return BulkStop.Items;
                    }
                }

                ItemObject item = selected.EquipmentElement.Item;
                if (_behavior.GetHeroCraftingStamina(_hero) <= SmithSnapshot.VanillaStaminaFloor)
                {
                    return BulkStop.Stamina;
                }

                if (!_vm.IsMainActionEnabled)
                {
                    return BulkStop.Materials;
                }

                return BulkReserve.KeepsReserve(CharcoalStock(), SmeltCharcoalDelta(item), BulkCharcoalReserve.Current())
                    ? (BulkStop?)null : BulkStop.Reserve;
            }

            public int Done { get; private set; }

            public bool Step()
            {
                int before = CountKind();
                _vm.Smelting.TrySmeltingSelectedItems(_hero);
                bool progressed = CountKind() < before;
                if (progressed)
                {
                    Done++;
                }

                return progressed;
            }

            private SmeltingItemVM FindItem(string key)
            {
                foreach (SmeltingItemVM item in _vm.Smelting.SmeltableItemList)
                {
                    if (ToStack(item).Key == key)
                    {
                        return item;
                    }
                }

                return null;
            }

            private int CountKind()
            {
                int count = 0;
                ItemRoster roster = MobileParty.MainParty.ItemRoster;
                for (int i = 0; i < roster.Count; i++)
                {
                    ItemRosterElement element = roster[i];
                    if (element.EquipmentElement.Item != null && element.EquipmentElement.Item.StringId == _kind)
                    {
                        count += element.Amount;
                    }
                }

                return count;
            }
        }
    }
}
