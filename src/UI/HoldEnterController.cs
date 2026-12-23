using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.Refinement;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.Smelting;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.WeaponDesign;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.ScreenSystem;

namespace SmithingSuite.UI
{
    /// <summary>
    /// Hold Enter to repeat the main action of the smithing screen (Slice 18, SPEC-SLICE18-HOLD-ENTER.md). One controller per
    /// crafting view model, attached by <see cref="HoldEnterMixin"/>; <see cref="TickActive"/> is driven once per frame by
    /// <c>SmithingSuiteSubModule.OnApplicationTick</c>. Neither this type's fields nor <see cref="TickActive"/>'s own body touch a
    /// UIExtenderEx type (the mixin helpers are only reached from methods that run once a controller is attached), so the
    /// submodule's tick stays safe when UIExtenderEx is missing: then nothing is ever attached.
    ///
    /// Timing and stop rules are engine-free (<see cref="HoldRepeat"/>, <see cref="HoldRun"/>). Each repeat goes through the
    /// vanilla path of a single click: the Slice 16 smelt and refine steppers, and <c>CraftingVM.ExecuteMainAction</c> for
    /// crafting with the result popup confirmed right away (D4). A short press is left to vanilla; from the threshold on,
    /// vanilla's own release action is suppressed by keeping <c>IsMainActionEnabled</c> false between steps; vanilla's
    /// <c>UpdateAll</c> restores the real state before every check and on settle (D2). Fail-safe: an exception
    /// is logged once and switches this controller off; the screen keeps working.
    /// </summary>
    public sealed class HoldEnterController
    {
        private static HoldEnterController s_active;

        // Cached once: a method-group conversion per tick would allocate a delegate every frame.
        private static readonly Func<bool> s_keyDown = ConfirmKey.IsDown;
        private static readonly Func<bool> s_screenReady = IsScreenReady;

        private readonly CraftingVM _vm;
        private readonly HoldRepeat _repeat = new HoldRepeat();
        private double _clockMs;
        private bool _failed;

        private HoldRun _run;
        private CraftStepper _craftStepper;
        private string _what;
        private Hero _hero;
        private HoldContext _context;
        private ICraftingCampaignBehavior _behavior;
        private int _staminaBefore;
        private HoldAction? _pendingQuestion;
        private long _pendingQuestionAtMs;
        private WeaponDesignResultPopupVM _heldPopup;
        private bool _heldPopupCanConfirm;
        private bool _abortFailureLogged;

        public HoldEnterController(CraftingVM vm)
        {
            _vm = vm ?? throw new ArgumentNullException(nameof(vm));
        }

        /// <summary>The controller of the open crafting screen, or null. For rig scenarios.</summary>
        public static HoldEnterController Active => s_active;

        public HoldPhase Phase => _repeat.Phase;

        /// <summary>The run in progress, or the last finished one (for rig scenarios).</summary>
        public HoldRun LastRun { get; private set; }

        /// <summary>Result popups confirmed by hold runs since this controller was attached (D4; for rig scenarios).</summary>
        public int AutoConfirmedPopups { get; private set; }

        internal static void Attach(HoldEnterController controller)
        {
            HoldEnterController previous = s_active;
            if (previous != null && previous != controller)
            {
                previous.Abort();
            }

            s_active = controller;
        }

        internal static void Detach(HoldEnterController controller)
        {
            if (controller != null && s_active == controller)
            {
                controller.Abort();
                s_active = null;
            }
        }

        public static void TickActive(float dt)
        {
            HoldEnterController controller = s_active;
            if (controller == null || controller._failed)
            {
                return;
            }

            try
            {
                controller.Tick(dt);
            }
            catch (Exception ex)
            {
                controller._failed = true;
                SmithingLog.Error("HoldEnterController: tick failed, hold Enter is off until the crafting screen reopens - " + ex);
                controller.Abort();
                controller.RestoreVanillaState();
            }
        }

        // Not inlined: keeps the mixin type out of TickActive's body (see the class comment).
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void RestoreVanillaState()
        {
            try
            {
                // The suppression may have left the main button disabled; vanilla decides it again.
                CraftingOverviewMixin.UpdateAll(_vm);
            }
            catch (Exception ex)
            {
                SmithingLog.Error("HoldEnterController: refreshing the crafting screen failed - " + ex);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void Tick(float dt)
        {
            _clockMs += dt * 1000.0;
            long now = (long)_clockMs;
            // Toggle, then the key (cheap, up on almost every frame), then the screen; toggle off = Enter stays vanilla (AC3).
            bool keyDown = HoldPolicy.KeyCounts(SmithingSuiteConfig.HoldEnterRepeat, s_keyDown, s_screenReady);
            bool canStart = _repeat.IsPressed && keyDown && CanStart();

            switch (_repeat.Tick(now, keyDown, canStart))
            {
                case HoldSignal.Begin:
                    Begin();
                    break;
                case HoldSignal.Step:
                    Step();
                    break;
                case HoldSignal.Released:
                    if (_run != null)
                    {
                        _run.Release();
                        Finish();
                    }

                    break;
                case HoldSignal.Settled:
                    // Vanilla decides the button state again; an order popup the hold left open can be confirmed again.
                    CraftingOverviewMixin.UpdateAll(_vm);
                    ReleaseHeldPopup();
                    break;
            }

            if (_repeat.SuppressesVanillaConfirm)
            {
                // CraftingVM.ExecuteConfirm runs ExecuteMainAction only while this is true (V2): no extra action on the release.
                // Restored by vanilla's UpdateAll before every check (HoldRun) and on settle.
                _vm.IsMainActionEnabled = false;
                if (_heldPopup != null)
                {
                    // ExecuteConfirm confirms an open result popup when CanConfirm (V2): the release must not close the order reward.
                    _heldPopup.CanConfirm = false;
                }
            }

            // A question that no longer fits (tab changed) or came too late is dropped, never shown out of context (D5).
            if (_pendingQuestion.HasValue && !HoldPolicy.KeepQuestion(_pendingQuestion.Value, CurrentAction(), _pendingQuestionAtMs, now))
            {
                _pendingQuestion = null;
            }

            // The question a hold asked for: never while the physical key is down, or the release would answer it (V7, D5).
            if (HoldPolicy.MayAsk(_pendingQuestion.HasValue, _repeat.SuppressesVanillaConfirm, ConfirmKey.IsDown(), InformationManager.IsAnyInquiryActive())
                && IsScreenReady())
            {
                AskPendingQuestion();
            }
        }

        // Order mode (D4): the popup of the craft that completed the order stays open for the player; its CanConfirm goes
        // back to exactly the value it had when the hold took it (vanilla's name check, V5).
        private void ReleaseHeldPopup()
        {
            WeaponDesignResultPopupVM popup = _heldPopup;
            _heldPopup = null;
            if (popup != null)
            {
                popup.CanConfirm = _heldPopupCanConfirm;
            }
        }

        // Vanilla's own refresh (materials, costs, stamina, main-action state); undoes the suppression before a check.
        private void RefreshVanillaState()
        {
            CraftingOverviewMixin.UpdateAll(_vm);
        }

        // ----- when a hold may start -----

        private static bool IsScreenReady()
        {
            Game game = Game.Current;
            if (game == null || game.GameStateManager == null || !(game.GameStateManager.ActiveState is CraftingState))
            {
                return false;
            }

            if (!(ScreenManager.TopScreen is ICraftingStateHandler) || InformationManager.IsAnyInquiryActive())
            {
                return false;
            }

            ScreenLayer focused = ScreenManager.FocusedLayer;
            return focused == null || !focused.IsFocusedOnInput();
        }

        /// <summary>The same gate vanilla's ExecuteConfirm passes before it runs the main action (V2), plus an enabled action.</summary>
        private bool CanStart()
        {
            CraftingVM vm = _vm;
            WeaponDesignVM design = vm.WeaponDesign;
            if (vm.CurrentCraftingHero == null || vm.CurrentCraftingHero.Hero == null || design == null)
            {
                return false;
            }

            return !IsPopupOpen() && !design.IsInFinalCraftingStage && vm.IsMainActionEnabled
                && (vm.IsInSmeltingMode || vm.IsInRefinementMode || vm.IsInCraftingMode);
        }

        /// <summary>Crafting history or one of the crafting popups is visible; a missing one counts as open.</summary>
        private bool IsPopupOpen()
        {
            WeaponDesignVM design = _vm.WeaponDesign;
            return design == null
                || (design.CraftingHistory != null && design.CraftingHistory.IsVisible)
                || design.CraftingOrderPopup == null || design.CraftingOrderPopup.IsVisible
                || design.WeaponClassSelectionPopup == null || design.WeaponClassSelectionPopup.IsVisible
                || _vm.CraftingHeroPopup == null || _vm.CraftingHeroPopup.IsVisible;
        }

        private HoldContext CurrentContext(HoldAction action)
        {
            Hero smith = _vm.CurrentCraftingHero == null ? null : _vm.CurrentCraftingHero.Hero;
            bool orderMode = _vm.WeaponDesign != null && _vm.WeaponDesign.IsInOrderMode;
            object recipe = action == HoldAction.Refine ? _vm.Refinement.CurrentSelectedAction : null;
            return new HoldContext(smith, orderMode, recipe, IsPopupOpen());
        }

        private HoldAction CurrentAction()
        {
            return _vm.IsInSmeltingMode ? HoldAction.Smelt : _vm.IsInRefinementMode ? HoldAction.Refine : HoldAction.Craft;
        }

        // ----- the run -----

        private void Begin()
        {
            HoldAction action = CurrentAction();
            _hero = _vm.CurrentCraftingHero.Hero;
            _behavior = Campaign.Current == null ? null : Campaign.Current.GetCampaignBehavior<ICraftingCampaignBehavior>();
            if (_behavior == null)
            {
                _repeat.Stop();
                return;
            }

            if (action == HoldAction.Smelt && SelectedSmeltIsProtected())
            {
                // Slice 16 D3: a protected selection is not destroyed by repeats and nothing else is picked silently.
                int stamina = _behavior.GetHeroCraftingStamina(_hero);
                InformationManager.DisplayMessage(new InformationMessage(
                    new TextObject(BulkActionMixin.NothingToSmeltText, null).ToString()));
                ProofLog.Hold(action, _vm.Smelting.CurrentSelectedItem.Name, 0, BulkStop.Items, stamina, stamina);
                _repeat.Stop();
                return;
            }

            if (HoldPolicy.NeedsConfirmation(action, SmithingSession.BulkSmeltConfirmed, SmithingSession.HoldCraftConfirmed))
            {
                // D5: this hold only asks - after the release, so the release cannot answer the question (V7).
                _pendingQuestion = action;
                _pendingQuestionAtMs = (long)_clockMs;
                _repeat.Stop();
                return;
            }

            IBulkStepper stepper = CreateStepper(action);
            if (stepper == null)
            {
                _repeat.Stop();
                return;
            }

            _staminaBefore = _behavior.GetHeroCraftingStamina(_hero);
            _context = CurrentContext(action);
            // The suppression keeps IsMainActionEnabled false between steps and the steppers read it: restore before each check.
            _run = new HoldRun(action, stepper, beforeCheck: RefreshVanillaState);
            LastRun = _run;
            Step();
        }

        private IBulkStepper CreateStepper(HoldAction action)
        {
            _craftStepper = null;
            switch (action)
            {
                case HoldAction.Smelt:
                    SmeltingItemVM selected = _vm.Smelting.CurrentSelectedItem;
                    if (selected == null)
                    {
                        return null;
                    }

                    _what = selected.Name;
                    return new BulkActionMixin.SmeltStepper(_vm, _hero, _behavior, selected.EquipmentElement.Item.StringId);

                case HoldAction.Refine:
                    RefinementActionItemVM recipe = _vm.Refinement.CurrentSelectedAction;
                    if (recipe == null)
                    {
                        return null;
                    }

                    _what = BulkActionMixin.Describe(recipe.RefineFormula);
                    return new BulkActionMixin.RefineStepper(_vm, _hero, _behavior);

                default:
                    _what = CurrentDesignName();
                    _craftStepper = new CraftStepper(this);
                    return _craftStepper;
            }
        }

        private void Step()
        {
            if (_run == null || _run.IsOver)
            {
                _repeat.Stop();
                return;
            }

            if (CurrentAction() != _run.Action || _context.EndsHold(CurrentContext(_run.Action)))
            {
                _run.End(BulkStop.Blocked);
            }
            else
            {
                try
                {
                    _run.Advance();
                    if (_craftStepper != null && _craftStepper.HeldOrderPopup != null)
                    {
                        // D4/D6: the craft completed the order; its popup stays open for the player and the run ends now.
                        _heldPopup = _craftStepper.HeldOrderPopup;
                        _heldPopupCanConfirm = _craftStepper.HeldOrderPopupCanConfirm;
                        _run.End(BulkStop.Order);
                    }
                }
                catch (Exception ex)
                {
                    _run.Fail();
                    SmithingLog.Error("HoldEnterController: hold step failed - " + ex);
                }
            }

            if (_run.IsOver)
            {
                Finish();
                _repeat.Stop();
            }
        }

        /// <summary>Writes the run's HOLD line once, refreshes the screen and tells the player about a reserve stop.</summary>
        private void Finish()
        {
            HoldRun run = _run;
            _run = null;
            if (run == null)
            {
                return;
            }

            try
            {
                CraftingOverviewMixin.UpdateAll(_vm);
            }
            catch (Exception ex)
            {
                SmithingLog.Error("HoldEnterController: refreshing the crafting screen failed - " + ex);
            }

            int staminaAfter = _behavior == null || _hero == null ? _staminaBefore : _behavior.GetHeroCraftingStamina(_hero);
            ProofLog.Hold(run.Action, _what, run.Done, run.Stop ?? BulkStop.Error, _staminaBefore, staminaAfter);
            if (run.Stop == BulkStop.Reserve || run.Stop == BulkStop.ReserveWood || run.Stop == BulkStop.ReserveOre)
            {
                BulkActionMixin.ShowReserveMessage(run.Stop.Value);
            }
        }

        /// <summary>
        /// The screen goes away (or another controller takes over, or a tick failed): an open run ends as blocked, nothing is
        /// asked. Never throws: it runs inside the engine's tick and the view model's finalize.
        /// </summary>
        private void Abort()
        {
            _pendingQuestion = null;
            HoldRun run = _run;
            _run = null;
            _repeat.Reset();
            try
            {
                ReleaseHeldPopup();
                if (run != null)
                {
                    run.End(BulkStop.Blocked);
                    int stamina = _behavior == null || _hero == null ? _staminaBefore : _behavior.GetHeroCraftingStamina(_hero);
                    ProofLog.Hold(run.Action, _what, run.Done, run.Stop ?? BulkStop.Blocked, _staminaBefore, stamina);
                }
            }
            catch (Exception ex)
            {
                if (!_abortFailureLogged)
                {
                    _abortFailureLogged = true;
                    SmithingLog.Error("HoldEnterController: ending the hold failed - " + ex);
                }
            }
        }

        // ----- the once-per-session questions (D5) -----

        private void AskPendingQuestion()
        {
            HoldAction? question = _pendingQuestion;
            _pendingQuestion = null;
            if (!question.HasValue)
            {
                return;
            }

            if (question.Value == HoldAction.Craft)
            {
                AskCraft();
            }
            else if (question.Value == HoldAction.Smelt)
            {
                AskSmelt();
            }
        }

        private void AskCraft()
        {
            string text = new TextObject("{=SmithingSuite_Hold_CraftAsk}Holding Enter crafts {DESIGN} again and again, about 3 per second. Each weapon keeps its generated name. " +
                    "It stops when you let go, when materials or stamina run out, or when an order is completed. Allow this for this session?", null)
                .SetTextVariable("DESIGN", CurrentDesignName())
                .ToString();
            string title = new TextObject("{=SmithingSuite_Hold_CraftTitle}Craft repeatedly", null).ToString();
            InformationManager.ShowInquiry(new InquiryData(
                title, text, true, true,
                GameTexts.FindText("str_yes").ToString(), GameTexts.FindText("str_no").ToString(),
                () =>
                {
                    SmithingSession.HoldCraftConfirmed = true;
                    ProofLog.Event("UI", "key", "Enter", "result", "hold craft confirmed");
                    ShowHoldAgain();
                },
                () => ProofLog.Event("UI", "key", "Enter", "result", "hold craft declined")));
            ProofLog.Event("UI", "key", "Enter", "result", "hold craft confirm shown");
        }

        /// <summary>The Slice 16 smelt question for "as many as possible" (same text and flag), asked by a hold.</summary>
        private void AskSmelt()
        {
            SmeltingItemVM selected = _vm.IsInSmeltingMode ? _vm.Smelting.CurrentSelectedItem : null;
            if (selected == null || BulkActionMixin.ToStack(selected).IsProtected)
            {
                return;
            }

            List<BulkSmeltStack> eligible = BulkSmeltSelection.Eligible(BulkActionMixin.SnapshotStacks(_vm), selected.EquipmentElement.Item.StringId);
            int reserveSteps = BulkReserve.StepsAllowed(BulkActionMixin.CharcoalStock(),
                BulkActionMixin.SmeltCharcoalDelta(selected.EquipmentElement.Item), BulkCharcoalReserve.Current());
            int planned = BulkSmeltSelection.Planned(eligible, BulkModifier.Ctrl, reserveSteps);
            if (planned == 0)
            {
                BulkActionMixin.ShowReserveMessage();
                return;
            }

            string text = new TextObject("{=SmithingSuite_Bulk_SmeltAsk}Smelt {COUNT} {?(COUNT > 1)}items{?}item{\\?}: {ITEMS}? Locked and protected items are skipped.", null)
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
                    ProofLog.Event("UI", "key", "Enter", "result", "hold smelt confirmed", "planned", planned.ToString());
                    ShowHoldAgain();
                },
                () => ProofLog.Event("UI", "key", "Enter", "result", "hold smelt declined")));
            ProofLog.Event("UI", "key", "Enter", "result", "hold smelt confirm shown", "planned", planned.ToString());
        }

        private static void ShowHoldAgain()
        {
            InformationManager.DisplayMessage(new InformationMessage(
                new TextObject("{=SmithingSuite_Hold_Again}Hold Enter again to repeat.", null).ToString()));
        }

        // ----- helpers -----

        private bool SelectedSmeltIsProtected()
        {
            SmeltingItemVM selected = _vm.Smelting.CurrentSelectedItem;
            return selected != null && BulkActionMixin.ToStack(selected).IsProtected;
        }

        /// <summary>The weapon type being crafted (vanilla names a crafted weapon "Crafted {template}").</summary>
        private static string CurrentDesignName()
        {
            CraftingState state = Game.Current == null ? null : Game.Current.GameStateManager.ActiveState as CraftingState;
            CraftingTemplate template = state == null || state.CraftingLogic == null ? null : state.CraftingLogic.CurrentCraftingTemplate;
            return template == null || template.TemplateName == null ? string.Empty : template.TemplateName.ToString();
        }

        private int Stamina()
        {
            return _behavior.GetHeroCraftingStamina(_hero);
        }

        /// <summary>
        /// One craft through vanilla's <c>CraftingVM.ExecuteMainAction</c> (V3), checked first like the Slice 16 steppers,
        /// with the result popup confirmed right after it (D4). In order mode the run ends after the order is completed (V6).
        /// </summary>
        private sealed class CraftStepper : IBulkStepper
        {
            private readonly HoldEnterController _owner;
            private readonly bool _orderMode;
            private int _crafted;

            public CraftStepper(HoldEnterController owner)
            {
                _owner = owner;
                _orderMode = owner._vm.WeaponDesign.IsInOrderMode;
            }

            /// <summary>Order mode: the result popup of the craft that completed the order, left open (D4); null otherwise.</summary>
            public WeaponDesignResultPopupVM HeldOrderPopup { get; private set; }

            /// <summary>The held popup's own CanConfirm when it was taken (vanilla's name check, V5); written back on settle.</summary>
            public bool HeldOrderPopupCanConfirm { get; private set; }

            public BulkStop? WhyBlocked()
            {
                CraftingVM vm = _owner._vm;
                if (_orderMode && _crafted > 0)
                {
                    return BulkStop.Order;
                }

                if (!vm.IsInCraftingMode || vm.WeaponDesign.IsInFinalCraftingStage)
                {
                    // Another tab, or a result popup that could not be confirmed.
                    return BulkStop.Blocked;
                }

                // Vanilla's materials and main-action state are current: HoldRun ran UpdateAll right before this check.
                if (_owner.Stamina() <= SmithSnapshot.VanillaStaminaFloor)
                {
                    return BulkStop.Stamina;
                }

                // CraftingVM.HaveMaterialsNeeded (V4).
                if (vm.PlayerCurrentMaterials.Any(m => m.ResourceChangeAmount + m.ResourceAmount < 0))
                {
                    return BulkStop.Materials;
                }

                // Pieces not unlocked, or the order cannot be completed with this design.
                return vm.IsMainActionEnabled ? (BulkStop?)null : BulkStop.Blocked;
            }

            public bool Step()
            {
                CraftingVM vm = _owner._vm;
                vm.ExecuteMainAction();
                WeaponDesignVM design = vm.WeaponDesign;
                if (!design.IsInFinalCraftingStage)
                {
                    // Vanilla returned early (materials or energy): nothing was crafted.
                    return false;
                }

                _crafted++;
                WeaponDesignResultPopupVM popup = design.CraftingResultPopup;
                if (_orderMode)
                {
                    // D4: the craft that completes the order keeps its popup (the reward) open; the run ends with "order".
                    HeldOrderPopup = popup;
                    HeldOrderPopupCanConfirm = popup != null && popup.CanConfirm;
                }
                else if (popup != null && popup.CanConfirm)
                {
                    popup.ExecuteFinalizeCrafting();
                    _owner.AutoConfirmedPopups++;
                }

                return true;
            }
        }
    }
}
