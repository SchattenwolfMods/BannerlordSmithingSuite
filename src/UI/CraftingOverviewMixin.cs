using System;
using System.Reflection;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;
using TaleWorlds.Localization;

namespace SmithingSuite.UI
{
    /// <summary>
    /// The "Smithy overview" button on the vanilla crafting screen (SPEC-SLICE10 E2-E4, R-W2..R-W5): a
    /// UIExtenderEx mixin on <see cref="CraftingVM"/> that feeds the prefab fragment
    /// <c>Prefabs\SmithingSuiteOverviewButton.xml</c> and opens the overview window on top of the crafting
    /// screen. When the window closes, the crafting view model is refreshed so stock, stamina and the smelting
    /// and refinement lists show what a run in the window changed.
    ///
    /// Fail-safe like the advisor mixin: every entry point is wrapped in try/catch and logs; the vanilla
    /// crafting screen must keep working if anything here breaks. Without UIExtenderEx this class is never
    /// constructed; the one-click town option does not depend on it.
    /// </summary>
    [ViewModelMixin]
    public sealed class CraftingOverviewMixin : BaseViewModelMixin<CraftingVM>
    {
        // Resolved once per session: the private CraftingVM.UpdateAll (materials bar, costs, every hero's stamina,
        // main-action state). Null with _updateAllResolved = true means the lookup failed (logged once).
        private static MethodInfo s_updateAll;
        private static bool s_updateAllResolved;

        private string _overviewButtonText;
        private BasicTooltipViewModel _overviewButtonHint;
        private BasicTooltipViewModel _overviewDisabledHint;
        private bool _canOpenOverview;

        public CraftingOverviewMixin(CraftingVM vm) : base(vm)
        {
            // Texts first and failure-safe: a constructor that throws would break the whole crafting screen.
            _overviewButtonText = Localized("{=SmithingSuite_CraftButton_Text}Smithy overview");
            string hint = Localized("{=SmithingSuite_CraftButton_Hint}Plan smelting and refining for all smiths in your party.");
            _overviewButtonHint = new BasicTooltipViewModel(() => hint);

            string disabledText = string.Empty;
            try
            {
                SmithyAccessDecision decision = EvaluateGate();
                _canOpenOverview = decision.Kind == SmithyAccessKind.Allowed;
                disabledText = DisabledTextFor(decision);
            }
            catch (Exception ex)
            {
                _canOpenOverview = false;
                disabledText = Localized("{=SmithingSuite_CraftButton_Denied}The smithy overview is not available right now.");
                SmithingLog.Error("CraftingOverviewMixin: could not evaluate the Craft access gate - " + ex);
            }

            _overviewDisabledHint = new BasicTooltipViewModel(() => disabledText);

            // Once per session, not per crafting screen: a failed XPath or constructor patch only shows a UIExtenderEx
            // warning, so this line is how the log proves the button exists (R-C3).
            if (!SmithingSession.OverviewButtonLogged)
            {
                SmithingSession.OverviewButtonLogged = true;
                SmithingLog.Line("CraftingOverviewMixin: Smithy overview button attached");
                SmithingLog.Flush();
            }
        }

        [DataSourceProperty]
        public string OverviewButtonText
        {
            get { return _overviewButtonText; }
            set
            {
                if (value != _overviewButtonText)
                {
                    _overviewButtonText = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel OverviewButtonHint
        {
            get { return _overviewButtonHint; }
            set
            {
                if (value != _overviewButtonHint)
                {
                    _overviewButtonHint = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public bool CanOpenOverview
        {
            get { return _canOpenOverview; }
            set
            {
                if (value != _canOpenOverview)
                {
                    _canOpenOverview = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel OverviewDisabledHint
        {
            get { return _overviewDisabledHint; }
            set
            {
                if (value != _overviewDisabledHint)
                {
                    _overviewDisabledHint = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// The button's command: opens the overview window on top of the crafting screen. The attribute is what
        /// makes UIExtenderEx register the method in the host view model's command table
        /// (<c>ViewModelComponent.CollectMixinMethods</c>); without it <c>ViewModel.ExecuteCommand</c> finds no
        /// method named like the binding on CraftingVM and silently does nothing.
        /// </summary>
        [DataSourceMethod]
        public void ExecuteOpenSmithyOverview()
        {
            SmithingLog.Line("CraftingOverviewMixin: open attempt - entered");
            try
            {
                if (!CanOpenOverview)
                {
                    SmithingLog.Line("CraftingOverviewMixin: open attempt - gate closed (CanOpenOverview false)");
                    ProofLog.Event("UI", "button", "SmithingSuiteOverviewButton", "result", "denied", "reason", "access gate closed");
                    return;
                }

                SmithingBehavior behavior = Campaign.Current == null ? null : Campaign.Current.GetCampaignBehavior<SmithingBehavior>();
                if (behavior == null)
                {
                    SmithingLog.Error("CraftingOverviewMixin: open attempt - SmithingBehavior is not registered, the overview cannot open");
                    ProofLog.Event("UI", "button", "SmithingSuiteOverviewButton", "result", "denied", "reason", "smithing behavior not registered");
                    return;
                }

                ProofLog.Event("UI", "button", "SmithingSuiteOverviewButton", "result", "clicked");
                // The screen saves its weapon locks only when it closes, but the planner reads the saved list.
                ViewModel.Smelting.SaveItemLockStates();
                behavior.OpenOverview(ranAny => RefreshCraftingScreen(ranAny));
                SmithingLog.Line("CraftingOverviewMixin: open attempt - OpenOverview returned");
            }
            catch (Exception ex)
            {
                SmithingLog.Error("CraftingOverviewMixin: open attempt - failed: " + ex);
            }
        }

        // The one place that asks the engine; the decision itself is SmithyAccess.Decide, shared with the town option.
        private static SmithyAccessDecision EvaluateGate()
        {
            Settlement settlement = Settlement.CurrentSettlement;
            bool canDo = false;
            bool shouldDisable = false;
            string text = null;
            if (settlement != null)
            {
                TextObject reason;
                canDo = Campaign.Current.Models.SettlementAccessModel.CanMainHeroDoSettlementAction(
                    settlement, SettlementAccessModel.SettlementAction.Craft, out shouldDisable, out reason);
                text = reason == null ? null : reason.ToString();
            }

            return SmithyAccess.Decide(settlement != null, canDo, shouldDisable, text);
        }

        private static string DisabledTextFor(SmithyAccessDecision decision)
        {
            switch (decision.Kind)
            {
                case SmithyAccessKind.NoSettlement:
                    return Localized("{=SmithingSuite_CraftButton_NoTown}Only available in a town.");
                case SmithyAccessKind.Denied:
                    return string.IsNullOrEmpty(decision.DisabledText)
                        ? Localized("{=SmithingSuite_CraftButton_Denied}The smithy overview is not available right now.")
                        : decision.DisabledText;
                default:
                    return string.Empty;
            }
        }

        private static string Localized(string keyedText)
        {
            return new TextObject(keyedText, null).ToString();
        }

        /// <summary>
        /// Brings the crafting view model up to date after the overview window closed (SPEC-SLICE10 R-W5, R-C2).
        /// The list refreshes, the stale-selection clears and UpdateAll always run (cheap, harmless). The hero update
        /// (it resets the refinement selection) only runs when a run happened in the window. Each step is independent
        /// so one failure does not skip the rest.
        /// </summary>
        private void RefreshCraftingScreen(bool ranAny)
        {
            RefreshCraftingScreen(ViewModel, ranAny);
        }

        /// <summary>Same refresh for other mixins on the crafting screen (the "Refine missing" button of SPEC-SLICE17).</summary>
        internal static void RefreshCraftingScreen(CraftingVM vm, bool ranAny)
        {
            if (vm == null)
            {
                return;
            }

            // Skill and difficulty of the smith (smelting XP); also resets the refinement default selection,
            // so only after a run - not when the window was just looked at.
            if (ranAny)
            {
                Step("UpdateCraftingHero", () =>
                {
                    if (vm.CurrentCraftingHero != null)
                    {
                        vm.UpdateCraftingHero(vm.CurrentCraftingHero);
                    }
                });
            }

            Step("Smelting.RefreshList", () =>
            {
                vm.Smelting.RefreshList();
                // The rebuilt list is in roster order while the header still shows the chosen sort.
                vm.Smelting.SortController.SortByCurrentState();
                // RefreshList keeps a CurrentSelectedItem that left the roster; vanilla smelting it would add
                // the materials and fail to remove the weapon (material duplication). Drop it (R-C2).
                var stale = vm.Smelting.CurrentSelectedItem;
                if (stale != null && !vm.Smelting.SmeltableItemList.Contains(stale))
                {
                    stale.IsSelected = false;
                    vm.Smelting.CurrentSelectedItem = null;
                }
            });

            Step("Refinement.RefreshRefinementActionsList", () =>
            {
                if (ranAny && vm.CurrentCraftingHero != null)
                {
                    vm.Refinement.RefreshRefinementActionsList(vm.CurrentCraftingHero.Hero);
                }

                var action = vm.Refinement.CurrentSelectedAction;
                if (action != null && !action.IsEnabled)
                {
                    action.IsSelected = false;
                    vm.Refinement.CurrentSelectedAction = null;
                }
            });

            Step("UpdateAll", () => UpdateAll(vm));
        }

        // Private CraftingVM.UpdateAll by cached reflection; if it is gone (game update), the public
        // ExecuteSwitchTo<current mode> does the same work and also ends in UpdateAll.
        internal static void UpdateAll(CraftingVM vm)
        {
            if (!s_updateAllResolved)
            {
                s_updateAllResolved = true;
                s_updateAll = typeof(CraftingVM).GetMethod("UpdateAll", BindingFlags.Instance | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                if (s_updateAll == null)
                {
                    SmithingLog.Error("CraftingOverviewMixin: crafting screen refresh through UpdateAll unavailable - using ExecuteSwitchTo<mode> instead");
                }
            }

            if (s_updateAll != null)
            {
                s_updateAll.Invoke(vm, null);
            }
            else if (vm.IsInSmeltingMode)
            {
                vm.ExecuteSwitchToSmelting();
            }
            else if (vm.IsInRefinementMode)
            {
                vm.ExecuteSwitchToRefinement();
            }
            else
            {
                vm.ExecuteSwitchToCrafting();
            }
        }

        private static void Step(string name, Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                SmithingLog.Error("CraftingOverviewMixin refresh step '" + name + "' failed - " + ex);
            }
        }
    }
}
