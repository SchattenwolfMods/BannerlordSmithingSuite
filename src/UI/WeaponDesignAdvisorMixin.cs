using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using Bannerlord.UIExtenderEx.Attributes;
using Bannerlord.UIExtenderEx.ViewModels;
using SmithingSuite.Advisor;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using static SmithingSuite.Advisor.AdvisorPresentation;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.CraftingSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.WeaponDesign;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Core.ViewModelCollection.Selector;
using TaleWorlds.Library;

namespace SmithingSuite.UI
{
    /// <summary>
    /// Crafting advisor (SPEC-SLICE4-5.md Slice 5, TODO 11): a UIExtenderEx view-model mixin on
    /// vanilla's <see cref="WeaponDesignVM"/> that scores the design the player is currently building
    /// and, on request, searches for the best design within the same template. The scored result is
    /// presented in a docked, non-modal panel opened from the crafting screen's own control cluster -
    /// see <c>Prefabs\AdvisorPopup.xml</c>. The player can keep working while it is open, so a stored
    /// suggestion is dropped as soon as the design moves away from it (<see cref="SuggestionValidity"/>).
    ///
    /// Two very different cost budgets share this class, per the spec's performance constraint:
    /// <list type="bullet">
    /// <item><see cref="OnRefresh"/> runs on every <c>WeaponDesignVM.RefreshItem()</c> call, which
    /// <c>GauntletCraftingScreen</c> may invoke every frame - it must stay cheap (read already
    /// engine-computed numbers, score them, short-circuit if nothing changed) and must never touch
    /// <c>Crafting.GenerateItem</c> or <see cref="DesignOptimizer"/>.</item>
    /// <item><see cref="ExecuteSuggestBest"/> runs only on the popup's button click and is allowed to
    /// be expensive - it is the only place in this class permitted to run the optimizer.</item>
    /// </list>
    ///
    /// Fail-safe by construction (AC15): every public entry point is wrapped in try/catch. Any
    /// exception closes the popup (<see cref="AdvisorIsPopupOpen"/> goes false) and is logged at most
    /// once, mirroring <see cref="EngineDesignEvaluator"/>'s own once-per-run failure logging - the
    /// vanilla crafting screen must keep working even if the game's <c>WeaponDesignVM</c> shape
    /// changes under this mixin in a future update.
    /// </summary>
    [ViewModelMixin("RefreshItem")]
    public sealed class WeaponDesignAdvisorMixin : BaseViewModelMixin<WeaponDesignVM>
    {
        // Display-only normalisation ceilings for the two axes the crafting template has no MaxValue
        // for (see FillRatioFor). These are chosen presentation constants, NOT game-derived limits:
        // above them the bar simply reads full while the number printed next to it stays exact.
        private const float EffectiveDamageDisplayCeiling = 100f;
        private const float SaleValueDisplayCeiling = 50000f;

        // Each distinct failure is logged once (not once per call) - RefreshItem can fire every frame, so a broken
        // mixin must not spam the log the same way EngineDesignEvaluator's own failures do not.
        // Deliberately an INSTANCE field, not static (code review FINDING 2, mirroring
        // EngineDesignEvaluator._hasLoggedFailure's own reasoning): a static flag would persist for
        // the whole game session across every crafting-screen open and every mixin instance, so one
        // benign first-frame exception would burn it and a genuinely different failure an hour later
        // would then log nothing while the popup just silently refused to open.
        private readonly SeenMessages _loggedFailures = new SeenMessages();

        // Separate one-shot flags per message (not a single shared bool): OnRefresh can fire every
        // frame, and the "not yet ready" case legitimately happens on the very first tick or two
        // before Crafting.GetCurrentCraftedItemObject() has a real design to return - it must log
        // once so that state is visible, but must never fire again once the advisor has started
        // succeeding, and must not prevent the success line from ever logging.
        private bool _hasLoggedFirstSuccess;
        private bool _hasLoggedNotYetReady;
        private bool _hasLoggedPopupOpened;

        // Root-cause fix (SPEC-SLICE4-5.md "Kontext"): WeaponDesignVM.CraftedItemObject is only ever
        // assigned in CraftingVM.ExecuteMainAction() - i.e. only after the player clicks the final
        // Craft button - so during design it was always null and the advisor never had data. The fix
        // reads the same private Crafting field vanilla's own WeaponDesignVM.RefreshStats() reads,
        // via reflection (WeaponDesignVM exposes no public accessor for it). The INSTANCE is never
        // cached: a weapon class change makes vanilla build a new Crafting and hand it to
        // WeaponDesignVM.OnCraftingLogicRefreshed, so a held reference would silently point at a
        // stale object (Apply would write into it). It is resolved afresh on every use, and a failed
        // resolution simply retries on the next call.

        // One-shot, separate from _loggedFailures (which covers the generic try/catch fail-safe):
        // this is a specific, actionable diagnosis - "the _crafting field is gone" - that must name
        // the field so a future maintainer does not have to rediscover this reflection dependency
        // from a generic exception message.
        private bool _hasLoggedCraftingFieldMissing;

        // The last successfully scored design (FINDING 5): pieces WITH their live sizes, template and the
        // smith's skill (switching smith changes the difficulty cap without touching any piece). A value
        // type, so comparing it on every refresh allocates nothing.
        private DesignFingerprint _lastDesign;

        private bool _advisorIsPopupOpen;
        private string _advisorExplanationText = string.Empty;
        private string _advisorDetailText = string.Empty;
        private MBBindingList<AdvisorAxisItemVM> _advisorAxes;
        private bool _advisorIsBusy;
        private bool _advisorIsSuggestButtonEnabled = true;
        // Static: the player's choice outlives the screen's view model; kept for this game session only.
        private static bool _advisorIsMounted;
        private string _advisorContextButtonText;
        // Set once in the constructor and never again, but written through the same full get/set
        // property shape every vanilla view model uses for bound members (WeaponDesignVM.RandomizeHint
        // and friends) rather than exposed read-only - a binding form vanilla nowhere relies on.
        private string _advisorTitleText;
        private string _advisorSuggestButtonText;
        private BasicTooltipViewModel _advisorTriggerHint;
        private BasicTooltipViewModel _advisorSuggestHint;
        private BasicTooltipViewModel _advisorContextHint;
        private BasicTooltipViewModel _advisorCloseHint;

        // Apply (SPEC-SLICE8-UI.md Part 2 (b)): the last LEGAL suggestion, kept so the button can
        // replay it, plus the planner's current verdict on it (drives enabled state and the hint).
        private DesignCandidate _lastSuggestion;
        private SuggestionAbsence _suggestionAbsence;
        private ApplyAvailability _applyAvailability = ApplyAvailability.NoSuggestion;
        private bool _advisorIsApplyEnabled;
        private string _advisorApplyButtonText;
        private string _advisorFooterCloseText;
        private string _advisorCurrentDesignText;
        private BasicTooltipViewModel _advisorApplyHint;
        // The smith (active crafting hero id) the suggestion was computed for; null when unknown.
        private string _lastSuggestionSmithId;
        private bool _hasLoggedHistoryUnreadable;
        // The design the suggestion was computed from, and the texts shown for it.
        private DesignFingerprint _suggestionBaseline;
        private string _suggestionText;
        private string _suggestionDetail;
        // True while Apply/restore switches pieces one by one: the half-changed designs in between are not the player's.
        private bool _isApplying;

        // The forging panel's usage selector; vanilla creates it once per design screen and only refills it.
        private SelectorVM<CraftingSecondaryUsageItemVM> _usageSelector;

        public WeaponDesignAdvisorMixin(WeaponDesignVM vm) : base(vm)
        {
            // Bridged once when the crafting screen (and this mixin) is constructed (code review
            // Slice 6 finding A): the player can reach this screen directly, without ever
            // clicking the town-menu option that was the only other Apply() call site, so
            // ScoreWeights.ForContext(...) below and in ExecuteSuggestBest would otherwise keep
            // scoring against compiled defaults for the whole session. Deliberately NOT in
            // OnRefresh - that can run every frame (see class doc). Safe no-op if MCM has not
            // registered the page yet.
            SmithingSuiteMcmSettings.Apply();

            // Switching smith changes the skill (and thus the cap and the verdict's context) without
            // calling RefreshItem, so the mixin would otherwise show stale numbers until the next
            // piece change. WeaponDesignVM.CurrentHeroCraftingSkill is an int property whose setter
            // raises PropertyChangedWithIntValue [V-BIN]; subscribing here and unsubscribing in
            // OnFinalize keeps the handler from outliving the screen.
            if (vm != null)
            {
                vm.PropertyChangedWithIntValue += OnViewModelIntPropertyChanged;
                // Choosing another usage re-runs only vanilla's stat refresh, never RefreshItem.
                _usageSelector = vm.SecondaryUsageSelector;
                if (_usageSelector != null)
                {
                    _usageSelector.PropertyChangedWithIntValue += OnUsageSelectorChanged;
                }
            }

            _advisorAxes = new MBBindingList<AdvisorAxisItemVM>();
            AdvisorTitleText = AdvisorTextRenderer.Title;
            AdvisorSuggestButtonText = AdvisorTextRenderer.SuggestButton;
            _advisorContextButtonText = AdvisorTextRenderer.ContextButtonLabel(CurrentContext());
            _advisorExplanationText = AdvisorTextRenderer.NoDesign;

            // Hints are built once and reused: BasicTooltipViewModel takes a delegate that the
            // tooltip system calls at hover time, so a single instance per button stays correct even
            // though the mixin's state changes underneath it.
            AdvisorTriggerHint = Hint(AdvisorTextRenderer.TriggerHint);
            AdvisorSuggestHint = Hint(AdvisorTextRenderer.SuggestHint);
            AdvisorContextHint = Hint(AdvisorTextRenderer.ContextHint);
            AdvisorCloseHint = Hint(AdvisorTextRenderer.CloseHint);
            AdvisorApplyButtonText = AdvisorTextRenderer.ApplyButton;
            AdvisorCurrentDesignText = AdvisorTextRenderer.CurrentDesignCaption;
            AdvisorFooterCloseText = AdvisorTextRenderer.FooterCloseButton;
            // Evaluated at hover time, so the one instance always explains the CURRENT state. The
            // popup shows it from an always-enabled wrapper (a disabled button gets no hover).
            AdvisorApplyHint = new BasicTooltipViewModel(() => AdvisorTextRenderer.ApplyHint(_applyAvailability));

            // One-shot, unconditional (the constructor itself only ever runs once per mixin
            // instance): confirms UIExtenderEx actually constructed this mixin, distinct from the
            // "mixins registered" line logged at UIExtenderEx.Apply() time, which only proves the
            // registration call happened, not that the game ever built an instance for a real
            // crafting screen.
            SmithingLog.Line("WeaponDesignAdvisorMixin: advisor mixin attached to WeaponDesignVM");
            // The crafting screen is opened independently of any town-menu run - the batching
            // optimisation does not apply here, so flush immediately (see SmithingLog.Flush()).
            SmithingLog.Flush();
        }

        [DataSourceProperty]
        public bool AdvisorIsPopupOpen
        {
            get { return _advisorIsPopupOpen; }
            set
            {
                if (value != _advisorIsPopupOpen)
                {
                    _advisorIsPopupOpen = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public string AdvisorTitleText
        {
            get { return _advisorTitleText; }
            set
            {
                if (value != _advisorTitleText)
                {
                    _advisorTitleText = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public string AdvisorSuggestButtonText
        {
            get { return _advisorSuggestButtonText; }
            set
            {
                if (value != _advisorSuggestButtonText)
                {
                    _advisorSuggestButtonText = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel AdvisorTriggerHint
        {
            get { return _advisorTriggerHint; }
            set
            {
                if (value != _advisorTriggerHint)
                {
                    _advisorTriggerHint = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel AdvisorSuggestHint
        {
            get { return _advisorSuggestHint; }
            set
            {
                if (value != _advisorSuggestHint)
                {
                    _advisorSuggestHint = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel AdvisorContextHint
        {
            get { return _advisorContextHint; }
            set
            {
                if (value != _advisorContextHint)
                {
                    _advisorContextHint = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel AdvisorCloseHint
        {
            get { return _advisorCloseHint; }
            set
            {
                if (value != _advisorCloseHint)
                {
                    _advisorCloseHint = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>The last legal suggestion Apply would replay, or null. Read-only; the rig scenario compares the design against it.</summary>
        public DesignCandidate LastSuggestion
        {
            get { return _lastSuggestion; }
        }

        /// <summary>Why Apply is or is not available right now (the key behind the button's enabled state and hint).</summary>
        public ApplyAvailability ApplyState
        {
            get { return _applyAvailability; }
        }

        [DataSourceProperty]
        public bool AdvisorIsApplyEnabled
        {
            get { return _advisorIsApplyEnabled; }
            set
            {
                if (value != _advisorIsApplyEnabled)
                {
                    _advisorIsApplyEnabled = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public string AdvisorFooterCloseText
        {
            get { return _advisorFooterCloseText; }
            set
            {
                if (value != _advisorFooterCloseText)
                {
                    _advisorFooterCloseText = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public string AdvisorCurrentDesignText
        {
            get { return _advisorCurrentDesignText; }
            set
            {
                if (value != _advisorCurrentDesignText)
                {
                    _advisorCurrentDesignText = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public string AdvisorApplyButtonText
        {
            get { return _advisorApplyButtonText; }
            set
            {
                if (value != _advisorApplyButtonText)
                {
                    _advisorApplyButtonText = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel AdvisorApplyHint
        {
            get { return _advisorApplyHint; }
            set
            {
                if (value != _advisorApplyHint)
                {
                    _advisorApplyHint = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>The headline under the axis rows: the verdict, the latest suggestion or a status message.</summary>
        [DataSourceProperty]
        public string AdvisorExplanationText
        {
            get { return _advisorExplanationText; }
            set
            {
                if (value != _advisorExplanationText)
                {
                    _advisorExplanationText = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>The second line under the headline (the suggestion's numbers), empty for plain messages.</summary>
        [DataSourceProperty]
        public string AdvisorDetailText
        {
            get { return _advisorDetailText; }
            set
            {
                if (value != _advisorDetailText)
                {
                    _advisorDetailText = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public MBBindingList<AdvisorAxisItemVM> AdvisorAxes
        {
            get { return _advisorAxes; }
            set
            {
                if (value != _advisorAxes)
                {
                    _advisorAxes = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public bool AdvisorIsBusy
        {
            get { return _advisorIsBusy; }
            set
            {
                if (value != _advisorIsBusy)
                {
                    _advisorIsBusy = value;
                    OnPropertyChanged();
                    // Derived, not independent state - the popup binds IsEnabled to this rather than
                    // to "!@AdvisorIsBusy" because vanilla's own prefabs never use "!@" negation
                    // syntax anywhere in the shipped GUI, so it is not a binding form worth risking.
                    AdvisorIsSuggestButtonEnabled = !value;
                }
            }
        }

        [DataSourceProperty]
        public bool AdvisorIsSuggestButtonEnabled
        {
            get { return _advisorIsSuggestButtonEnabled; }
            set
            {
                if (value != _advisorIsSuggestButtonEnabled)
                {
                    _advisorIsSuggestButtonEnabled = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public bool AdvisorIsMounted
        {
            get { return _advisorIsMounted; }
            set
            {
                if (value != _advisorIsMounted)
                {
                    _advisorIsMounted = value;
                    OnPropertyChanged();
                }
            }
        }

        [DataSourceProperty]
        public string AdvisorContextButtonText
        {
            get { return _advisorContextButtonText; }
            set
            {
                if (value != _advisorContextButtonText)
                {
                    _advisorContextButtonText = value;
                    OnPropertyChanged();
                }
            }
        }

        /// <summary>
        /// UIExtenderEx patches <c>WeaponDesignVM.RefreshItem()</c> to call this afterwards.
        /// <c>RefreshItem()</c> runs on piece/scale changes and on <c>ReloadPieces</c>, and may be
        /// called often (SPEC-SLICE4-5.md TODO 11's performance constraint), so this method must do
        /// only cheap work and short-circuit the instant nothing changed - see
        /// <see cref="RefreshFromCurrentItem"/>. It is NOT called when the smith is switched
        /// (<c>CraftingVM.UpdateCraftingHero</c> only refreshes skill and difficulty), which is why
        /// the constructor subscribes to <c>CurrentHeroCraftingSkill</c> changes separately.
        /// </summary>
        public override void OnRefresh()
        {
            bool changed = RefreshFromCurrentItem(force: false);
            // Apply's availability depends on the live design including piece sizes, which the change
            // check covers, so it is re-planned only on a change (planning allocates) and only once a
            // suggestion exists. A smith switch re-plans in OnViewModelIntPropertyChanged only when the
            // new smith's skill differs; the click itself always re-plans and refuses another smith.
            if (changed && _lastSuggestion != null)
            {
                try
                {
                    UpdateApplyState();
                }
                catch (Exception ex)
                {
                    AdvisorIsPopupOpen = false;
                    LogFailureOnce(ex);
                }
            }
        }

        public override void OnFinalize()
        {
            WeaponDesignVM vm = ViewModel;
            if (vm != null)
            {
                vm.PropertyChangedWithIntValue -= OnViewModelIntPropertyChanged;
            }
            if (_usageSelector != null)
            {
                _usageSelector.PropertyChangedWithIntValue -= OnUsageSelectorChanged;
            }
            base.OnFinalize();
        }

        private void OnUsageSelectorChanged(object sender, PropertyChangedWithIntValueEventArgs e)
        {
            // Vanilla refills the list through an empty state; only a listed selection counts.
            if (e.PropertyName == nameof(SelectorVM<CraftingSecondaryUsageItemVM>.SelectedIndex)
                && _usageSelector.GetCurrentItem() != null)
            {
                OnRefresh();
            }
        }

        private void OnViewModelIntPropertyChanged(object sender, PropertyChangedWithIntValueEventArgs e)
        {
            if (e.PropertyName == nameof(WeaponDesignVM.CurrentHeroCraftingSkill))
            {
                // Forced re-score: this fires on a smith switch, where no piece changed. Cheap path
                // only (never the optimizer), like the context toggle.
                RefreshFromCurrentItem(force: true);
                // A different smith makes the stored suggestion stale (skill cap, difficulty).
                if (_lastSuggestion != null)
                {
                    try
                    {
                        UpdateApplyState();
                    }
                    catch (Exception ex)
                    {
                        AdvisorIsPopupOpen = false;
                        LogFailureOnce(ex);
                    }
                }
            }
        }

        [DataSourceMethod]
        public void ExecuteOpenAdvisorPopup()
        {
            try
            {
                AdvisorIsPopupOpen = true;
                ProofLog.Event("ADVISOR", "action", "open", "button", "SmithingSuiteAdvisorButton", "axes", AdvisorAxes.Count.ToString());

                if (!_hasLoggedPopupOpened)
                {
                    _hasLoggedPopupOpened = true;
                    SmithingLog.Line("WeaponDesignAdvisorMixin: advisor popup opened with "
                        + AdvisorAxes.Count + " axes");
                    // The crafting screen has no town-menu run around it - the batching
                    // optimisation does not apply here (see SmithingLog.Flush()).
                    SmithingLog.Flush();
                }
            }
            catch (Exception ex)
            {
                AdvisorIsPopupOpen = false;
                LogFailureOnce(ex);
            }
        }

        [DataSourceMethod]
        public void ExecuteCloseAdvisorPopup()
        {
            Close("AdvisorCloseButton");
        }

        // The footer Close button (UI principle 2) closes the same way; only the logged widget id differs.
        [DataSourceMethod]
        public void ExecuteCloseAdvisorFooter()
        {
            Close("AdvisorFooterCloseButton");
        }

        private void Close(string buttonId)
        {
            AdvisorIsPopupOpen = false;
            ProofLog.Event("ADVISOR", "action", "close", "button", buttonId);
        }

        [DataSourceMethod]
        public void ExecuteToggleMountedContext()
        {
            try
            {
                AdvisorIsMounted = !AdvisorIsMounted;
                AdvisorContextButtonText = AdvisorTextRenderer.ContextButtonLabel(CurrentContext());
                // The suggestion was searched with the other context's weights.
                DropSuggestion("context");
                ProofLog.Event("ADVISOR", "action", "context", "button", "AdvisorContextButton", "context", AdvisorIsMounted ? "mounted" : "on-foot");
                // Context flips ScoreWeights.ForContext's axis weights - force a rescore even though
                // the design key itself has not changed, so the toggle takes visible effect
                // immediately instead of waiting for the next incidental RefreshItem tick. Still just
                // the cheap read-and-score path, never the optimizer.
                RefreshFromCurrentItem(force: true);
            }
            catch (Exception ex)
            {
                AdvisorIsPopupOpen = false;
                LogFailureOnce(ex);
            }
        }

        /// <summary>
        /// The one entry point allowed to run <see cref="DesignOptimizer"/> - explicit user action
        /// only, never from <see cref="OnRefresh"/> (SPEC-SLICE4-5.md TODO 11). Builds the search
        /// universe from what <see cref="WeaponDesignVM.PieceLists"/> already exposes rather than
        /// re-querying <c>ICraftingCampaignBehavior.IsOpened</c> itself, and guards against re-entry
        /// so a double-click cannot start a second search while one is already running.
        ///
        /// Runs synchronously on this button-click handler - deliberately NOT on a background
        /// thread. <c>Crafting.GenerateItem</c> (what <see cref="DesignOptimizer"/> calls through
        /// <see cref="IDesignEvaluator"/>) builds real <c>ItemObject</c>s and touches
        /// <c>MBObjectManager</c>; Bannerlord's engine types are not documented as thread-safe, and
        /// a concurrency fault there would be far worse than the stutter this is meant to prevent.
        /// The bound against a freeze is instead <see cref="Stopwatch"/>-based wall-clock time
        /// (<see cref="SmithingSuiteConfig.AdvisorTimeBudgetMs"/>), bridged into
        /// <see cref="OptimizerOptions.ShouldAbort"/> - <see cref="DesignOptimizer"/> itself stays
        /// engine-free and deterministic (AC8) and owns no clock of its own; this is the only place
        /// in the mixin permitted to own one, because it is the UI-thread caller that actually needs
        /// the wall-clock guarantee. <c>AdvisorEvaluationBudget</c> alone cannot provide that
        /// guarantee: each evaluation's real cost is unknown and machine-dependent, so a count-only
        /// budget can still block the render thread for a perceptible time on a slow machine.
        /// </summary>
        [DataSourceMethod]
        public void ExecuteSuggestBest()
        {
            if (AdvisorIsBusy)
            {
                return;
            }

            AdvisorIsBusy = true;
            try
            {
                // Bridged again at the start of the one entry point allowed to run the optimizer
                // (code review Slice 6 finding A): a value the player changes in MCM between
                // opening the crafting screen and clicking "Suggest best" - the evaluation budget
                // or any axis weight - must take effect on this search, not the next one. Inside
                // the try so a bridging exception is caught by this method's existing fail-safe
                // (AC15) instead of escaping. Never in OnRefresh, which can run every frame.
                SmithingSuiteMcmSettings.Apply();

                WeaponDesignVM vm = ViewModel;
                if (vm == null)
                {
                    return;
                }

                MountedContext context = CurrentContext();
                ScoreWeights weights = ScoreWeights.ForContext(context);
                if (weights.AllZero)
                {
                    SetExplanation(AdvisorTextRenderer.AllWeightsZero(context));
                    ProofLog.Event("ADVISOR", "action", "suggest", "button", "AdvisorSuggestButton", "best_found", "no",
                        "reason", "all weights zero", "context", context == MountedContext.Mounted ? "mounted" : "on-foot");
                    return;
                }

                // The template comes from the LIVE Crafting, not from vm.CurrentCraftedWeaponTemplateId (see LiveTemplateId).
                // No stale fallback for the search: without a live Crafting there is nothing to optimize for.
                Crafting crafting = ResolveCrafting();
                string templateId = crafting?.CurrentCraftingTemplate?.StringId;
                if (string.IsNullOrEmpty(templateId))
                {
                    SetExplanation(AdvisorTextRenderer.ApplyHint(ApplyAvailability.NoCrafting));
                    ProofLog.Event("ADVISOR", "action", "suggest", "button", "AdvisorSuggestButton", "best_found", "no", "reason", "no crafting");
                    NoteNothingFound();
                    return;
                }

                PieceCatalogue catalogue = BuildCatalogue(vm, templateId);
                if (catalogue.AvailablePieces.Count == 0)
                {
                    SetExplanation(AdvisorTextRenderer.NoUnlockedPieces);
                    ProofLog.Event("ADVISOR", "action", "suggest", "button", "AdvisorSuggestButton", "best_found", "no", "reason", "no unlocked pieces");
                    NoteNothingFound();
                    return;
                }

                // Capped at the SELECTED smith's crafting skill, not vm.MaxDifficulty (a constant 300):
                // vanilla never blocks a harder design, but above skill it costs quality odds, so the
                // optimizer goes above it only when nothing within it exists, and the text says so. [V-BIN] public int,
                // refreshed whenever the crafting screen's smith changes.
                int skill = vm.CurrentHeroCraftingSkill;
                DesignFingerprint live = ReadLiveDesign(crafting, skill);
                // In order mode the order's own usage is searched and only designs passing it count.
                CraftingOrder order = ActiveOrder(vm);
                string usageId = order == null ? live.UsageId : order.GetStatWeapon()?.WeaponDescriptionId;
                UsageCatalogueResult usage = UsageCatalogue.Restrict(catalogue,
                    UsagePieceIds(crafting.CurrentCraftingTemplate, usageId), UsedSlots(crafting.CurrentCraftingTemplate));
                if (usage.MissingSlots.Count > 0)
                {
                    SetExplanation(AdvisorTextRenderer.NoPiecesForUsage(UsageName(usageId), usage.MissingSlots));
                    ProofLog.Event("ADVISOR", "action", "suggest", "button", "AdvisorSuggestButton", "best_found", "no",
                        "reason", "no unlocked pieces for usage", "usage", usageId,
                        "slots", string.Join(",", usage.MissingSlots));
                    NoteNothingFound();
                    return;
                }

                DesignCandidate seed = BuildSeed(crafting, live);

                // The wall-clock guard (see this method's class doc): owned here, not by
                // DesignOptimizer, so the optimizer stays a deterministic, engine-free, unit-tested
                // pure search and this UI-thread caller alone carries the timing dependency. Clamped
                // to >= 0 at this read site, mirroring SmithingSuiteConfig.SmeltStaminaSharePercent's
                // own clamp-at-the-read-site pattern - a corrupted or future bad config/save value
                // must not go negative, which would make ElapsedMilliseconds > timeBudgetMs trivially
                // true forever and silently disable the search on every call.
                var searchClock = Stopwatch.StartNew();
                int timeBudgetMs = Math.Max(0, SmithingSuiteConfig.AdvisorTimeBudgetMs);
                int evaluationBudget = SmithingSuiteConfig.AdvisorEvaluationBudget;
                var options = new OptimizerOptions(evaluationBudget, context, weights, skill,
                    shouldAbort: () => searchClock.ElapsedMilliseconds > timeBudgetMs);
                var optimizer = new DesignOptimizer(new EngineDesignEvaluator(usageId, EngineDesignEvaluator.OrderCheck(order)));
                OptimizationResult result = optimizer.Optimize(seed, usage.Catalogue, options);

                LogIfAbortedOnTime(result, searchClock.ElapsedMilliseconds, timeBudgetMs, evaluationBudget);

                SuggestionData described = DescribeSuggestion(result, skill, forOrder: order != null);
                SetExplanation(AdvisorTextRenderer.Suggestion(described), AdvisorTextRenderer.SuggestionDetail(described));
                _suggestionBaseline = live;
                _suggestionText = AdvisorExplanationText;
                _suggestionDetail = AdvisorDetailText;
                // Only a verified, legal design may ever be applied (FINDING 1): a refusal clears it.
                _lastSuggestion = described.Key == AdvisorSuggestionKey.Suggestion ? result.Best : null;
                _lastSuggestionSmithId = CurrentSmithId();
                _suggestionAbsence = SuggestionAbsence.NothingFound;
                ProofLog.Event("ADVISOR", "action", "suggest", "button", "AdvisorSuggestButton",
                    "best_found", _lastSuggestion != null ? "yes" : "no",
                    "score", _lastSuggestion != null ? ProofFormat.Number(result.Score.CombatTotal) : "-",
                    "difficulty", _lastSuggestion != null ? result.BestDifficulty.ToString() : "-",
                    "skill", skill.ToString(),
                    "evals", result.EvaluationsUsed.ToString(),
                    "budget_exhausted", result.BudgetExhausted ? "yes" : "no",
                    "context", context == MountedContext.Mounted ? "mounted" : "on-foot",
                    "seed", live.DescribePieces(),
                    "usage", usageId ?? "-",
                    "order", live.OrderKey ?? "-");
                UpdateApplyState();
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
                ShowSearchFailure(ex);
            }
            finally
            {
                AdvisorIsBusy = false;
            }
        }

        /// <summary>
        /// A failed search keeps the popup open and says so there; the earlier suggestion is dropped.
        /// Guarded on its own, as the failure may have been in the UI it writes to.
        /// </summary>
        private void ShowSearchFailure(Exception failure)
        {
            try
            {
                ProofLog.Event("ADVISOR", "action", "suggest", "button", "AdvisorSuggestButton", "best_found", "no",
                    "reason", "error: " + failure.Message);
                bool hadSuggestion = _lastSuggestion != null;
                DropSuggestion("search failed");
                if (!hadSuggestion)
                {
                    NoteNothingFound();
                }

                SetExplanation(AdvisorTextRenderer.SearchFailed);
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
            }
        }

        /// <summary>
        /// Apply (SPEC-SLICE8-UI.md D7, D8): puts the last suggestion on the design through vanilla's
        /// own public path - per slot <see cref="WeaponDesignVM.SwitchToPiece"/> (which resets the
        /// piece to 100 %) then <see cref="Crafting.ScaleThePiece"/>, mirroring vanilla's internal
        /// <c>SetDesignManually</c> - then <see cref="WeaponDesignVM.RefreshItem"/> and ONE
        /// <see cref="Crafting.UpdateHistory"/>, so a single vanilla Undo restores the previous
        /// design. Spends nothing (materials, gold and stamina are only touched by vanilla's Craft).
        /// No confirmation: it is reversible. Everything that can be checked is checked before the
        /// first change; if a vanilla call still throws, the previous design is put back, the failure
        /// is logged and shown, and the vanilla screen is left alone (SPEC-SLICE4-5.md AC15).
        /// </summary>
        [DataSourceMethod]
        public void ExecuteApplySuggestion()
        {
            try
            {
                WeaponDesignVM vm = ViewModel;
                if (vm == null || AdvisorIsBusy)
                {
                    return;
                }

                ApplyPlan plan = UpdateApplyState();
                if (plan.Availability != ApplyAvailability.Available)
                {
                    // A click can arrive on a stale enabled button (e.g. the smith changed): say why
                    // nothing happens instead of ignoring it silently.
                    SetExplanation(AdvisorTextRenderer.ApplyHint(plan.Availability));
                    ProofLog.Event("ADVISOR", "action", "apply", "button", "AdvisorApplyButton", "result", "denied", "reason", plan.Availability.ToString());
                    return;
                }

                // Fresh on every use: a weapon class change replaces vanilla's Crafting object.
                Crafting crafting = ResolveCrafting();
                if (crafting == null || crafting.CurrentCraftingTemplate == null
                    || crafting.CurrentCraftingTemplate.StringId != _lastSuggestion.TemplateId)
                {
                    FailApply("the crafting logic is missing or is for another weapon template than the suggestion", null);
                    return;
                }

                var steps = new List<AppliedPiece>();
                foreach (ApplyOperation op in plan.Operations)
                {
                    CraftingPiece piece = FindUnlockedPiece(vm, op);
                    if (piece == null)
                    {
                        FailApply("piece '" + op.PieceId + "' is not an unlocked piece of this design screen", null);
                        return;
                    }

                    steps.Add(new AppliedPiece(piece, op.ScalePercentage));
                }

                List<AppliedPiece> before = ReadCurrentPieces(crafting);
                // In order mode the suggestion was searched under the order's usage (see the search), so that one is selected.
                string usageId = ActiveOrder(vm)?.GetStatWeapon()?.WeaponDescriptionId ?? SelectedUsageId(crafting);
                bool baselineRecorded = false;
                _isApplying = true;
                try
                {
                    // Vanilla records history after each manual change, but not after the screen's
                    // automatic initial selection - without this, the one Undo would jump to a design
                    // the player never saw. No-op when the current design is already the recorded one.
                    EnsureCurrentDesignRecorded(crafting, before);
                    baselineRecorded = true;
                    ApplyPieces(vm, crafting, steps);
                    vm.RefreshItem();
                    SelectUsage(vm, crafting, usageId);
                    crafting.UpdateHistory();
                }
                catch (Exception ex)
                {
                    bool restored = RestorePieces(vm, crafting, before);
                    try
                    {
                        SelectUsage(vm, crafting, usageId);
                    }
                    catch (Exception usageEx)
                    {
                        SmithingLog.Error("WeaponDesignAdvisorMixin: could not reselect the usage - " + usageEx.Message);
                    }
                    if (!restored && baselineRecorded)
                    {
                        // The half-changed design is not in vanilla's history, so Undo would skip the
                        // baseline recorded above. Record it, so ONE Undo reaches that baseline.
                        // Never without a baseline: then the half-applied design would be the only entry.
                        try
                        {
                            crafting.UpdateHistory();
                        }
                        catch (Exception historyEx)
                        {
                            SmithingLog.Error("WeaponDesignAdvisorMixin: could not record the half-applied design for Undo - " + historyEx.Message);
                        }
                    }

                    _isApplying = false;
                    DropSuggestionIfStale(ReadLiveDesign(crafting, 0));
                    FailApply("vanilla call failed", ex, restored, baselineRecorded);
                    return;
                }
                finally
                {
                    _isApplying = false;
                }

                // The design IS applied from here on: a failure below must never claim otherwise.
                ProofLog.Event("ADVISOR", "action", "apply", "button", "AdvisorApplyButton", "result", "ok", "pieces", steps.Count.ToString());
                try
                {
                    // vm.RefreshItem() above already re-scored through OnRefresh; this only catches up if
                    // the crafted item was not ready then (a no-op otherwise).
                    RefreshFromCurrentItem(force: false);
                    DropSuggestionIfStale(ReadLiveDesign(crafting, 0));
                    UpdateApplyState();
                    SmithingLog.Line("WeaponDesignAdvisorMixin: applied suggestion with " + steps.Count + " pieces");
                    SmithingLog.Flush();
                }
                catch (Exception postEx)
                {
                    SmithingLog.Error("WeaponDesignAdvisorMixin: suggestion applied, but refreshing the advisor afterwards failed - "
                        + postEx.GetType().Name + ": " + postEx.Message);
                    try
                    {
                        SetExplanation(AdvisorTextRenderer.ApplyDoneStaleDisplay);
                    }
                    catch (Exception textEx)
                    {
                        SmithingLog.Error("WeaponDesignAdvisorMixin: could not show the stale-display note - " + textEx.Message);
                    }

                    try
                    {
                        UpdateApplyState();
                    }
                    catch (Exception stateEx)
                    {
                        SmithingLog.Error("WeaponDesignAdvisorMixin: could not update the Apply button afterwards - " + stateEx.Message);
                        AdvisorIsApplyEnabled = false;
                    }
                }
            }
            catch (Exception ex)
            {
                FailApply("unexpected error", ex);
            }
        }

        private sealed class AppliedPiece
        {
            public CraftingPiece Piece { get; }
            public int Scale { get; }

            public AppliedPiece(CraftingPiece piece, int scale)
            {
                Piece = piece;
                Scale = scale;
            }
        }

        private static void ApplyPieces(WeaponDesignVM vm, Crafting crafting, List<AppliedPiece> pieces)
        {
            foreach (AppliedPiece step in pieces)
            {
                vm.SwitchToPiece(WeaponDesignElement.CreateUsablePiece(step.Piece, step.Scale));
                crafting.ScaleThePiece(step.Piece.PieceType, step.Scale);
            }
        }

        /// <summary>The live design's valid pieces and sizes, read from the engine's design (the piece view models never carry the size).</summary>
        private static List<AppliedPiece> ReadCurrentPieces(Crafting crafting)
        {
            var pieces = new List<AppliedPiece>();
            WeaponDesignElement[] used = crafting.SelectedPieces;
            for (int i = 0; used != null && i < used.Length; i++)
            {
                if (used[i] != null && used[i].IsValid && used[i].CraftingPiece != null)
                {
                    pieces.Add(new AppliedPiece(used[i].CraftingPiece, used[i].ScalePercentage));
                }
            }

            return pieces;
        }

        /// <summary>Best-effort: puts the pre-Apply design back after a failed Apply; never throws. False when the restore itself failed.</summary>
        private static bool RestorePieces(WeaponDesignVM vm, Crafting crafting, List<AppliedPiece> before)
        {
            try
            {
                ApplyPieces(vm, crafting, before);
                vm.RefreshItem();
                return true;
            }
            catch (Exception ex)
            {
                SmithingLog.Error("WeaponDesignAdvisorMixin: could not restore the design after a failed Apply - " + ex.Message);
                return false;
            }
        }

        private static CraftingPiece FindUnlockedPiece(WeaponDesignVM vm, ApplyOperation op)
        {
            if (vm.PieceLists == null)
            {
                return null;
            }

            foreach (CraftingPieceListVM pieceList in vm.PieceLists)
            {
                if (pieceList?.Pieces == null)
                {
                    continue;
                }

                foreach (CraftingPieceVM pieceVm in pieceList.Pieces)
                {
                    CraftingPiece piece = pieceVm?.CraftingPiece?.CraftingPiece;
                    if (piece != null && pieceVm.PlayerHasPiece && (int)piece.PieceType == op.PieceType && piece.StringId == op.PieceId)
                    {
                        return piece;
                    }
                }
            }

            return null;
        }

        /// <summary>
        /// Adds a history entry for the current design unless vanilla's history already ends in it.
        /// Reads Crafting's private history (no public accessor); if that is not possible the guard is
        /// skipped and Apply still works, only the Undo target may then be an older design.
        /// </summary>
        private static void EnsureCurrentDesignRecorded(Crafting crafting, List<AppliedPiece> current)
        {
            WeaponDesign recorded;
            if (!TryReadRecordedDesign(crafting, out recorded))
            {
                // UpdateApplyState keeps Apply unavailable in this case; never write without the baseline.
                throw new InvalidOperationException("crafting history is not readable, the Undo baseline cannot be guaranteed");
            }

            var recordedPieces = new List<AppliedPiece>();
            if (recorded != null)
            {
                foreach (WeaponDesignElement element in recorded.UsedPieces)
                {
                    if (element != null && element.IsValid && element.CraftingPiece != null)
                    {
                        recordedPieces.Add(new AppliedPiece(element.CraftingPiece, element.ScalePercentage));
                    }
                }
            }

            bool same = recordedPieces.Count == current.Count;
            for (int i = 0; same && i < current.Count; i++)
            {
                same = recordedPieces[i].Piece == current[i].Piece && recordedPieces[i].Scale == current[i].Scale;
            }

            if (!same)
            {
                crafting.UpdateHistory();
            }
        }

        private const BindingFlags HistoryFlags = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly FieldInfo HistoryField = typeof(Crafting).GetField("_history", HistoryFlags);
        private static readonly FieldInfo HistoryIndexField = typeof(Crafting).GetField("_currentHistoryIndex", HistoryFlags);

        /// <summary>
        /// Reads vanilla's private design history. False = the history cannot be read at all (field
        /// renamed or retyped); true with a null <paramref name="recorded"/> = readable but empty.
        /// </summary>
        private static bool TryReadRecordedDesign(Crafting crafting, out WeaponDesign recorded)
        {
            recorded = null;
            if (HistoryField == null || HistoryIndexField == null || !typeof(List<WeaponDesign>).IsAssignableFrom(HistoryField.FieldType)
                || HistoryIndexField.FieldType != typeof(int))
            {
                return false;
            }

            // A null list (field present, not yet created) is readable-empty, not unreadable.
            var history = HistoryField.GetValue(crafting) as List<WeaponDesign>;
            int index = (int)HistoryIndexField.GetValue(crafting);
            recorded = history != null && index >= 0 && index < history.Count ? history[index] : null;
            return true;
        }

        private void FailApply(string reason, Exception ex, bool designRestored = true, bool undoBaseline = true)
        {
            SmithingLog.Error("WeaponDesignAdvisorMixin: Apply failed, design " + (designRestored ? "left unchanged" : "NOT restored") + " - " + reason
                + (ex == null ? string.Empty : " (" + ex.GetType().Name + ": " + ex.Message + ")"));
            ProofLog.Event("ADVISOR", "action", "apply", "button", "AdvisorApplyButton", "result", "failed", "restored", designRestored ? "yes" : "no", "reason", reason);
            try
            {
                // Score whatever is on screen NOW, so a later RefreshItem sees no change and cannot
                // replace the failure message with a verdict.
                RefreshFromCurrentItem(force: false);
                SetExplanation(designRestored ? AdvisorTextRenderer.ApplyFailed
                    : undoBaseline ? AdvisorTextRenderer.ApplyFailedNotRestored : AdvisorTextRenderer.ApplyFailedNoUndo);
                UpdateApplyState();
            }
            catch (Exception inner)
            {
                SmithingLog.Error("WeaponDesignAdvisorMixin: could not show the Apply failure - " + inner.Message);
            }
        }

        /// <summary>Re-plans Apply against the live design and publishes enabled state; the hint reads <see cref="_applyAvailability"/>.</summary>
        private ApplyPlan UpdateApplyState()
        {
            WeaponDesignVM vm = ViewModel;
            Crafting crafting = vm == null ? null : ResolveCrafting();
            bool undoReadable = true;
            if (crafting != null)
            {
                WeaponDesign unused;
                undoReadable = TryReadRecordedDesign(crafting, out unused);
                if (!undoReadable && !_hasLoggedHistoryUnreadable)
                {
                    _hasLoggedHistoryUnreadable = true;
                    SmithingLog.Error("WeaponDesignAdvisorMixin: Crafting._history/_currentHistoryIndex not readable - Apply is disabled "
                        + "because one Undo could not be guaranteed to restore the previous design");
                }
            }

            ApplyPlan plan = AdvisorApplyPlanner.Plan(_lastSuggestion, crafting == null ? null : BuildCurrentDesign(crafting),
                vm == null ? null : LiveTemplateId(vm), _lastSuggestionSmithId, CurrentSmithId(),
                craftingAvailable: crafting != null, undoAvailable: undoReadable, absence: _suggestionAbsence);
            _applyAvailability = plan.Availability;
            AdvisorIsApplyEnabled = plan.Availability == ApplyAvailability.Available;
            return plan;
        }

        /// <summary>The id of the smith vanilla currently crafts with (public behavior API), or null when unknown.</summary>
        private static string CurrentSmithId()
        {
            ICraftingCampaignBehavior behavior = Campaign.Current?.GetCampaignBehavior<ICraftingCampaignBehavior>();
            return behavior?.GetActiveCraftingHero()?.StringId;
        }

        private DesignCandidate BuildCurrentDesign(Crafting crafting)
        {
            return ReadLiveDesign(crafting, 0).ToCandidate();
        }

        /// <summary>
        /// The one reading of the live design: <c>Crafting.SelectedPieces</c>, indexed by piece type and
        /// carrying the real sizes. The piece view models (<c>CraftingPieceVM.CraftingPiece</c>) are
        /// shared elements fixed at 100 % and must never be read for the size (T-0620). Allocation-free:
        /// <c>SelectedPieces</c> returns the design's own array.
        /// </summary>
        private DesignFingerprint ReadLiveDesign(Crafting crafting, int skill)
        {
            WeaponDesignElement[] slots = crafting?.CurrentWeaponDesign?.UsedPieces;
            return new DesignFingerprint(crafting?.CurrentCraftingTemplate?.StringId, skill,
                ReadSlot(slots, CraftingPiece.PieceTypes.Blade), ReadSlot(slots, CraftingPiece.PieceTypes.Guard),
                ReadSlot(slots, CraftingPiece.PieceTypes.Handle), ReadSlot(slots, CraftingPiece.PieceTypes.Pommel),
                SelectedUsageId(crafting), OrderKey(ActiveOrder(ViewModel)));
        }

        /// <summary>The crafting order being filled, or null in free crafting.</summary>
        private static CraftingOrder ActiveOrder(WeaponDesignVM vm)
        {
            return vm != null && vm.IsInOrderMode ? vm.ActiveCraftingOrder?.CraftingOrder : null;
        }

        private static string OrderKey(CraftingOrder order)
        {
            return order == null ? null : order.OrderOwner?.StringId + "/" + order.PreCraftedWeaponDesignItem?.StringId;
        }

        /// <summary>The usage selected in the forging panel, as the id the crafted item's weapons carry.</summary>
        private string SelectedUsageId(Crafting crafting)
        {
            return UsageSelection.SelectedId(EngineDesignEvaluator.UsageIds(crafting?.GetCurrentCraftedItemObject()),
                ViewModel?.SecondaryUsageSelector?.GetCurrentItem()?.UsageIndex);
        }

        /// <summary>Vanilla's player-facing name of a usage (as in its own selector), or null when unknown.</summary>
        private static string UsageName(string usageId)
        {
            return usageId == null ? null : GameTexts.FindText("str_weapon_usage", usageId).ToString();
        }

        /// <summary>The piece ids a design needs for this usage, or null when the template does not list it.</summary>
        private static IEnumerable<string> UsagePieceIds(CraftingTemplate template, string usageId)
        {
            int index = usageId == null ? -1 : template.GetIndexOfUsageDataWithId(usageId);
            return index < 0 ? null : template.WeaponDescriptions[index].AvailablePieces.Select(p => p.StringId);
        }

        private static IEnumerable<int> UsedSlots(CraftingTemplate template)
        {
            return Enumerable.Range(0, (int)CraftingPiece.PieceTypes.NumberOfPieceTypes)
                .Where(slot => template.IsPieceTypeUsable((CraftingPiece.PieceTypes)slot));
        }

        /// <summary>
        /// Selects the usage by id. Vanilla keeps the selection by list position when pieces change,
        /// so after Apply the same position can mean another usage.
        /// </summary>
        private static void SelectUsage(WeaponDesignVM vm, Crafting crafting, string usageId)
        {
            SelectorVM<CraftingSecondaryUsageItemVM> selector = vm.SecondaryUsageSelector;
            if (selector == null)
            {
                return;
            }

            int position = UsageSelection.SelectorPositionFor(selector.ItemList.Select(i => i.UsageIndex).ToList(),
                EngineDesignEvaluator.UsageIds(crafting.GetCurrentCraftedItemObject()), usageId);
            if (position >= 0)
            {
                selector.SelectedIndex = position;
                selector.ItemList[position].IsSelected = true;
            }
        }

        private static SlotPiece ReadSlot(WeaponDesignElement[] slots, CraftingPiece.PieceTypes type)
        {
            int index = (int)type;
            WeaponDesignElement element = slots != null && index < slots.Length ? slots[index] : null;
            CraftingPiece piece = element?.CraftingPiece;
            return piece == null || !element.IsValid
                ? default(SlotPiece)
                : new SlotPiece(piece.StringId, piece.PieceTier, element.ScalePercentage);
        }

        /// <summary>
        /// One-line diagnostic for the case a player is most likely to report as "the suggestion
        /// looks poor": the search aborted on the wall-clock guard rather than exhausting the count
        /// budget or converging. Distinguishes "aborted on time" from "aborted on count" by
        /// comparing <see cref="OptimizationResult.EvaluationsUsed"/> against the configured count
        /// budget rather than adding a second bool to <see cref="OptimizationResult"/> for it: if
        /// the search stopped early (<see cref="OptimizationResult.BudgetExhausted"/>) but used
        /// fewer evaluations than the count budget allowed, the count budget cannot be what stopped
        /// it - only <see cref="OptimizerOptions.ShouldAbort"/> could have. Logged via
        /// <see cref="SmithingLog"/> exactly like every other call site in this class - <c>Line</c>
        /// already no-ops when <see cref="SmithingSuiteConfig.VerboseLogging"/> is off, and
        /// <c>Flush</c> is called unconditionally because this call site has no town-menu run around
        /// it to batch into (see <see cref="SmithingLog.Flush"/>).
        /// </summary>
        private static void LogIfAbortedOnTime(OptimizationResult result, long elapsedMs, int timeBudgetMs, int evaluationBudget)
        {
            if (!result.BudgetExhausted || result.EvaluationsUsed >= evaluationBudget)
            {
                return;
            }

            SmithingLog.Line("WeaponDesignAdvisorMixin: suggest-best search aborted on time budget ("
                + timeBudgetMs + "ms) after " + elapsedMs + "ms elapsed, " + result.EvaluationsUsed
                + " evaluations used - returning best design found so far");
            SmithingLog.Flush();
        }

        /// <summary>
        /// The shared cheap path behind both <see cref="OnRefresh"/> (every incidental tick) and
        /// <see cref="ExecuteToggleMountedContext"/> (an explicit but still-cheap re-score): reads
        /// the engine's already-computed stats for the live design and scores them via
        /// <see cref="WeaponScorer"/>. Never calls <c>Crafting.GenerateItem</c> or
        /// <see cref="DesignOptimizer"/> - those are reserved for <see cref="ExecuteSuggestBest"/>.
        ///
        /// <paramref name="force"/> = false is the per-frame path: if the live design (template, four
        /// pieces with their sizes, skill) equals the last scored one, this returns immediately without
        /// recomputing anything, allocating anything, or raising a single property-changed event -
        /// the difference between a smooth crafting screen and a per-frame stutter (FINDING 5). The
        /// field is only committed after a score was computed, so a failed attempt is retried.
        /// </summary>
        /// <returns>True when the design (or skill) differs from the last scored one.</returns>
        private bool RefreshFromCurrentItem(bool force)
        {
            // Outside the try: if publishing the new rating throws, OnRefresh must still re-plan
            // Apply for the changed design instead of keeping the previous button state.
            bool changed = false;
            try
            {
                WeaponDesignVM vm = ViewModel;
                if (vm == null)
                {
                    return false;
                }

                Crafting crafting = ResolveCrafting();
                DesignFingerprint live = ReadLiveDesign(crafting, vm.CurrentHeroCraftingSkill);
                changed = !live.Equals(_lastDesign);
                if (!force && !changed)
                {
                    return false;
                }

                DropSuggestionIfStale(live);

                WeaponStats stats = ReadCurrentWeaponStats(crafting, live.UsageId);
                if (stats == null)
                {
                    // Do NOT commit the cache here. RefreshFromCurrentItem can run before
                    // Crafting.GetCurrentCraftedItemObject() has a real design to return (e.g. the
                    // very first tick, or an incomplete design mid-selection) - stats is null on
                    // that call even though the player has (or is about to have) a real selection.
                    // Committing the cache before this null check would latch that failed attempt as
                    // "the current design", every subsequent frame would then read as unchanged, and
                    // OnRefresh would short-circuit before ever reaching the scoring code below - the
                    // advisor would stay empty for the rest of the session no matter what the player
                    // crafted. Leaving the cache untouched here means the next frame is not
                    // "unchanged" yet and retries.
                    if (!_hasLoggedNotYetReady)
                    {
                        _hasLoggedNotYetReady = true;
                        SmithingLog.Line("WeaponDesignAdvisorMixin: crafted item not yet available, advisor waiting for a design");
                        // The crafting screen has no town-menu run around it - the batching
                        // optimisation does not apply here (see SmithingLog.Flush()).
                        SmithingLog.Flush();
                    }
                    return changed;
                }

                MountedContext context = CurrentContext();
                ScoreWeights weights = ScoreWeights.ForContext(context);
                WeaponScore score = WeaponScorer.Score(stats, context, weights);

                // Commit only now that a score was actually computed - see the comment on the
                // stats == null branch above for why an early-out must never reach this line.
                _lastDesign = live;
                if (changed)
                {
                    ProofLog.Event("ADVISOR", "action", "rate", "template", live.TemplateId,
                        "blade", live.Blade.ToString(), "guard", live.Guard.ToString(),
                        "handle", live.Handle.ToString(), "pommel", live.Pommel.ToString(),
                        "skill", live.Skill.ToString(), "usage", live.UsageId ?? "-");
                }

                UpdateAxes(score, crafting, live.UsageId);
                AdvisorCurrentDesignText = AdvisorTextRenderer.CurrentDesignCaptionFor(UsageName(live.UsageId));
                // The design (or context) changed - any previously computed suggestion no longer
                // describes what is on screen, so the explanation falls back to the fresh verdict.
                SetExplanation(AdvisorTextRenderer.Verdict(BuildVerdict(score, context)), AdvisorTextRenderer.VerdictDetail);
                // Back on the design the suggestion was made for (e.g. Undo): Apply works again, so show what it would set.
                if (_lastSuggestion != null && _lastSuggestionSmithId == CurrentSmithId()
                    && SuggestionValidity.Assess(_lastSuggestion, _suggestionBaseline, live) == SuggestionState.Applicable)
                {
                    SetExplanation(_suggestionText, _suggestionDetail);
                }

                if (!_hasLoggedFirstSuccess)
                {
                    _hasLoggedFirstSuccess = true;
                    SmithingLog.Line("WeaponDesignAdvisorMixin: advisor data ready, scored "
                        + score.Axes.Count + " axes");
                    // The crafting screen has no town-menu run around it - the batching
                    // optimisation does not apply here (see SmithingLog.Flush()).
                    SmithingLog.Flush();
                }

                return changed;
            }
            catch (Exception ex)
            {
                AdvisorIsPopupOpen = false;
                LogFailureOnce(ex);
                return changed;
            }
        }

        /// <summary>
        /// Reads the engine's LIVE design preview - not <see cref="WeaponDesignVM.CraftedItemObject"/>,
        /// which is only ever assigned on the final Craft button click (see the class doc and the
        /// <c>_crafting</c> field comment for the full root-cause story). Mirrors vanilla's own
        /// <c>WeaponDesignVM.RefreshStats()</c>: <c>Crafting.GetCurrentCraftedItemObject()</c> returns
        /// a cached item that <c>Crafting.ReIndex()</c> regenerates on every piece switch / rescale,
        /// so it always matches what is currently on screen, and is cheap to call (no
        /// <c>Crafting.GenerateItem</c>, honouring this class's per-frame budget). The result is
        /// projected through <see cref="EngineDesignEvaluator.ToWeaponStats"/> - the exact same
        /// mapping <see cref="EngineDesignEvaluator"/>'s own (expensive) evaluator uses - so this
        /// cheap path can never silently drift from it.
        /// </summary>
        private static WeaponStats ReadCurrentWeaponStats(Crafting crafting, string usageId)
        {
            if (crafting == null)
            {
                return null;
            }

            ItemObject item = crafting.GetCurrentCraftedItemObject();
            if (item == null)
            {
                return null;
            }

            WeaponComponentData weapon = EngineDesignEvaluator.WeaponFor(item, usageId);
            return weapon == null ? null : EngineDesignEvaluator.ToWeaponStats(weapon, item);
        }

        /// <summary>
        /// Resolves <c>WeaponDesignVM</c>'s private <c>_crafting</c> field - there is no public
        /// accessor (see the class doc). Uses <see cref="BaseViewModelMixin{TViewModel}.GetPrivate{TValue}"/>,
        /// the mixin base class's own reflection helper (already used and tested by every other
        /// UIExtenderEx mixin), rather than hand-rolled <c>System.Reflection</c> - one fewer
        /// reflection-shaped dependency for this class to own. NOT cached: vanilla replaces
        /// its Crafting object on a weapon class change (<c>WeaponDesignVM.OnCraftingLogicRefreshed</c>), so
        /// every use reads the field afresh. A null result (e.g. called before the VM has finished
        /// constructing) retries on the next call instead of permanently
        /// disabling the advisor - only a genuine, permanent failure (e.g. a future game patch renames
        /// the field) keeps failing, and that case is logged loudly exactly once via
        /// <see cref="_hasLoggedCraftingFieldMissing"/> so the cause is obvious in the log instead of
        /// yet another silently-empty panel.
        /// </summary>
        private Crafting ResolveCrafting()
        {
            Crafting crafting = GetPrivate<Crafting>("_crafting");
            if (crafting == null)
            {
                if (!_hasLoggedCraftingFieldMissing)
                {
                    _hasLoggedCraftingFieldMissing = true;
                    SmithingLog.Line("WeaponDesignAdvisorMixin: could not resolve WeaponDesignVM's "
                        + "private field '_crafting' via GetPrivate<Crafting> - advisor disabled "
                        + "until this is fixed for the current game version");
                    // The crafting screen has no town-menu run around it - the batching
                    // optimisation does not apply here (see SmithingLog.Flush()).
                    SmithingLog.Flush();
                }
                return null;
            }

            return crafting;
        }

        /// <summary>
        /// The id of the weapon template the design screen is crafting RIGHT NOW, read from the live
        /// <c>Crafting.CurrentCraftingTemplate</c>. Root cause of the stale-template bug (T-0612):
        /// <c>WeaponDesignVM.CurrentCraftedWeaponTemplateId</c> is only assigned in
        /// <c>WeaponDesignVM.RefreshValues()</c>, which runs at the end of the popup's
        /// <c>RefreshWeaponDesignMode</c> - NOT when <c>SelectPrimaryWeaponClass</c> (public) swaps in a
        /// new Crafting via <c>OnCraftingLogicRefreshed</c>. After a direct class change that property
        /// still names the OLD template while the piece lists and the Crafting are already the new ones, so
        /// the optimizer evaluated new-class pieces against the old template and stamped the old id on the
        /// suggestion. Falls back to the VM property only when the Crafting cannot be resolved.
        /// </summary>
        private string LiveTemplateId(WeaponDesignVM vm)
        {
            Crafting crafting = ResolveCrafting();
            string id = crafting?.CurrentCraftingTemplate?.StringId;
            return string.IsNullOrEmpty(id) ? vm.CurrentCraftedWeaponTemplateId : id;
        }

        private void UpdateAxes(WeaponScore score, Crafting crafting, string usageId)
        {
            float reachMax;
            float speedMax;
            float handlingMax;
            ReadTemplateStatMaxima(crafting, usageId, out reachMax, out speedMax, out handlingMax);

            if (AdvisorAxes == null)
            {
                AdvisorAxes = new MBBindingList<AdvisorAxisItemVM>();
            }

            AdvisorAxes.Clear();
            foreach (ScoreAxis axis in score.Axes)
            {
                float fillRatio = FillRatioFor(axis.Kind, axis.Value, reachMax, speedMax, handlingMax);
                AdvisorAxes.Add(new AdvisorAxisItemVM(
                    AdvisorTextRenderer.AxisName(axis.Kind),
                    AdvisorTextRenderer.AxisValue(axis.Kind, axis.Value),
                    AdvisorTextRenderer.Reason(axis.Reason),
                    fillRatio));
            }
        }

        /// <summary>
        /// The bar denominators the game itself uses on this screen. <c>Crafting.GetStatDatas</c> is
        /// what feeds vanilla's own stat rows: for every stat the current template exposes it yields
        /// the live value plus the template's <c>MaxValue</c> for that stat, so reusing those maxima
        /// makes the advisor's reach / speed / handling bars fill to exactly the same fraction as the
        /// vanilla bars a few centimetres to the left. Only called when the design actually changed,
        /// never on an idle frame.
        ///
        /// Attack speed takes the larger of the template's thrust and swing maxima: the scorer picks
        /// whichever attack mode penetrates better and reports that mode's speed under one axis name,
        /// so a single shared denominator is the only one under which the bar stays comparable when
        /// the chosen mode flips. A stat the template does not expose leaves its maximum at 0, which
        /// <see cref="FillRatioFor"/> reads as "no bar" rather than dividing by zero.
        /// </summary>
        private static void ReadTemplateStatMaxima(Crafting crafting, string usageId, out float reachMax, out float speedMax, out float handlingMax)
        {
            reachMax = 0f;
            speedMax = 0f;
            handlingMax = 0f;
            if (crafting == null)
            {
                return;
            }

            // GetStatDatas indexes the crafted item's weapons.
            int usageIndex = UsageSelection.IndexFor(EngineDesignEvaluator.UsageIds(crafting.GetCurrentCraftedItemObject()), usageId);
            foreach (CraftingStatData stat in crafting.GetStatDatas(Math.Max(0, usageIndex)))
            {
                if (!stat.IsValid)
                {
                    continue;
                }

                switch (stat.Type)
                {
                    case CraftingTemplate.CraftingStatTypes.WeaponReach:
                        reachMax = Math.Max(reachMax, stat.MaxValue);
                        break;
                    case CraftingTemplate.CraftingStatTypes.ThrustSpeed:
                    case CraftingTemplate.CraftingStatTypes.SwingSpeed:
                        speedMax = Math.Max(speedMax, stat.MaxValue);
                        break;
                    case CraftingTemplate.CraftingStatTypes.Handling:
                        handlingMax = Math.Max(handlingMax, stat.MaxValue);
                        break;
                }
            }
        }

        /// <summary>
        /// How full an axis's bar is drawn, always in 0..1. Reach, attack speed and handling divide
        /// by the template's own maximum for the matching crafting stat (see
        /// <see cref="ReadTemplateStatMaxima"/>). Effective damage and sale value have no template
        /// maximum to borrow - effective damage is this mod's own armour-model figure and sale value
        /// is unbounded gold - so they divide by a documented display constant instead. A
        /// non-positive denominator yields an empty bar rather than a division by zero, and the
        /// result is clamped so a value above the ceiling reads as full while the number printed next
        /// to the bar stays exact.
        ///
        /// Keyed on <see cref="AdvisorAxisKind"/>, not on the axis's display name: the axis's
        /// identity is now part of the Advisor layer's public API, so this lookup no longer depends
        /// on English wording that a translation - or a copy-edit - could silently invalidate. An
        /// axis kind with no ceiling defined here still falls through to an empty bar next to a
        /// still-correct number.
        /// </summary>
        private static float FillRatioFor(AdvisorAxisKind kind, float value, float reachMax, float speedMax, float handlingMax)
        {
            float ceiling;
            switch (kind)
            {
                case AdvisorAxisKind.Reach:
                    ceiling = reachMax;
                    break;
                case AdvisorAxisKind.AttackSpeed:
                    ceiling = speedMax;
                    break;
                case AdvisorAxisKind.Handling:
                    ceiling = handlingMax;
                    break;
                case AdvisorAxisKind.EffectiveDamage:
                    ceiling = EffectiveDamageDisplayCeiling;
                    break;
                case AdvisorAxisKind.SaleValue:
                    ceiling = SaleValueDisplayCeiling;
                    break;
                default:
                    ceiling = 0f;
                    break;
            }

            if (ceiling <= 0f)
            {
                return 0f;
            }

            float ratio = value / ceiling;
            if (ratio < 0f)
            {
                return 0f;
            }

            return ratio > 1f ? 1f : ratio;
        }

        private void DropSuggestionIfStale(DesignFingerprint live)
        {
            if (!_isApplying && _lastSuggestion != null
                && SuggestionValidity.Assess(_lastSuggestion, _suggestionBaseline, live) == SuggestionState.Stale)
            {
                DropSuggestion("design changed");
            }
        }

        private void DropSuggestion(string reason)
        {
            if (_lastSuggestion == null)
            {
                return;
            }

            _lastSuggestion = null;
            _suggestionAbsence = SuggestionAbsence.Discarded;
            // No old "Suggested: ..." may stay, even when no verdict can be computed to replace it.
            SetExplanation(string.Empty);
            UpdateApplyState();
            ProofLog.Event("ADVISOR", "action", "discard", "reason", reason);
        }

        /// <summary>A search that ends without a design says so on Apply, unless an earlier suggestion still stands.</summary>
        private void NoteNothingFound()
        {
            if (_lastSuggestion == null)
            {
                _suggestionAbsence = SuggestionAbsence.NothingFound;
                UpdateApplyState();
            }
        }

        private void SetExplanation(string text, string detail = "")
        {
            AdvisorExplanationText = text;
            AdvisorDetailText = detail;
        }

        /// <summary>
        /// The unlocked universe the optimizer is allowed to search: every piece across
        /// <see cref="WeaponDesignVM.PieceLists"/> whose <c>PlayerHasPiece</c> flag is already true -
        /// that flag was set from <c>ICraftingCampaignBehavior.IsOpened</c> when the VM built the
        /// list, so reading it here is "using what the VM already exposes" rather than re-querying
        /// the engine for unlocked state a second time (SPEC-SLICE4-5.md TODO 11).
        ///
        /// [V-BIN] Verified by decompiling TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.
        /// WeaponDesign.CraftingPieceVM and TaleWorlds.CampaignSystem.CampaignBehaviors.
        /// CraftingCampaignBehavior (ilspycmd against the game's v1.4.7 assemblies, code review
        /// FINDING 4): <c>CraftingPieceVM.PlayerHasPiece</c> is assigned verbatim from the
        /// <c>isOpened</c> constructor parameter, and <c>WeaponDesignVM</c> populates every
        /// <c>CraftingPieceVM</c> with
        /// <c>bool flag2 = _craftingBehavior.IsOpened(weaponDesignElement.CraftingPiece, _crafting.CurrentCraftingTemplate);</c>
        /// - i.e. <c>PlayerHasPiece</c> IS <c>ICraftingCampaignBehavior.IsOpened</c>, not an
        /// approximation of it. <c>CraftingCampaignBehavior.IsOpened</c> reads:
        /// <code>
        /// public bool IsOpened(CraftingPiece craftingPiece, CraftingTemplate craftingTemplate)
        /// {
        ///     if (!craftingPiece.IsGivenByDefault)
        ///     {
        ///         return _openedPartsDictionary[craftingTemplate].Contains(craftingPiece);
        ///     }
        ///     return true;
        /// }
        /// </code>
        /// so it unconditionally counts every <c>IsGivenByDefault</c> piece as unlocked in addition to
        /// player-researched ones - exactly "unlocked" per AC13, no narrower and no wider. The filter
        /// below is correct as written; no change was needed.
        /// </summary>
        private static PieceCatalogue BuildCatalogue(WeaponDesignVM vm, string templateId)
        {
            var pieces = new List<DesignPiece>();
            if (vm.PieceLists != null)
            {
                foreach (CraftingPieceListVM pieceList in vm.PieceLists)
                {
                    if (pieceList?.Pieces == null)
                    {
                        continue;
                    }

                    foreach (CraftingPieceVM pieceVm in pieceList.Pieces)
                    {
                        if (pieceVm == null || pieceVm.IsEmpty || !pieceVm.PlayerHasPiece)
                        {
                            continue;
                        }

                        CraftingPiece piece = pieceVm.CraftingPiece?.CraftingPiece;
                        if (piece == null || string.IsNullOrEmpty(piece.StringId))
                        {
                            continue;
                        }

                        pieces.Add(new DesignPiece(piece.StringId, pieceVm.PieceType, pieceVm.Tier, AdvisorSearchPolicy.DefaultScalePercentage,
                            piece.Name?.ToString()));
                    }
                }
            }

            return new PieceCatalogue(templateId, pieces, AdvisorSearchPolicy.ScaleSteps);
        }

        /// <summary>
        /// The design on screen, at its real sizes, as the optimizer's starting point - read through
        /// <see cref="ReadLiveDesign"/> like change detection and Apply, plus the player-facing names.
        /// </summary>
        private static DesignCandidate BuildSeed(Crafting crafting, DesignFingerprint live)
        {
            return live.ToCandidate(slot => crafting.CurrentWeaponDesign.UsedPieces[slot].CraftingPiece.Name?.ToString());
        }

        /// <summary>
        /// The scoring context the popup's toggle currently selects. The bound
        /// <see cref="AdvisorIsMounted"/> flag is the single source of truth for it, so every reader
        /// - the two scoring paths and the toggle's own caption - goes through here rather than
        /// repeating the ternary and risking one of them drifting.
        /// </summary>
        private MountedContext CurrentContext()
        {
            return AdvisorIsMounted ? MountedContext.Mounted : MountedContext.OnFoot;
        }

        private static BasicTooltipViewModel Hint(string text)
        {
            return new BasicTooltipViewModel(() => text);
        }

        private void LogFailureOnce(Exception ex)
        {
            if (!_loggedFailures.FirstTime(ex.Message))
            {
                return;
            }

            // Error() flushes immediately: the crafting screen has no town-menu run around it.
            SmithingLog.Error("WeaponDesignAdvisorMixin: exception - " + ex.Message);
        }
    }

    /// <summary>
    /// One scored axis row in the advisor popup. A plain <see cref="ViewModel"/> (not the mixin
    /// itself) because <see cref="MBBindingList{T}"/> item templates bind against real view-model
    /// instances - one per <see cref="WeaponScore.Axes"/> entry, rebuilt whenever the design changes.
    /// </summary>
    public sealed class AdvisorAxisItemVM : ViewModel
    {
        private string _name;
        private string _valueText;
        private string _reason;
        private float _fillRatio;

        private readonly BasicTooltipViewModel _hint;

        public AdvisorAxisItemVM(string name, string valueText, string reason, float fillRatio)
        {
            _name = name;
            _valueText = valueText;
            _reason = reason;
            _fillRatio = fillRatio;
            // Evaluated at hover time, so the tooltip always shows the current reason.
            _hint = new BasicTooltipViewModel(() => _reason);
        }

        /// <summary>The row's tooltip: why this axis has this value.</summary>
        [DataSourceProperty]
        public BasicTooltipViewModel Hint
        {
            get { return _hint; }
        }

        [DataSourceProperty]
        public string Name
        {
            get { return _name; }
            set
            {
                if (value != _name)
                {
                    _name = value;
                    OnPropertyChangedWithValue(value, "Name");
                }
            }
        }

        [DataSourceProperty]
        public string ValueText
        {
            get { return _valueText; }
            set
            {
                if (value != _valueText)
                {
                    _valueText = value;
                    OnPropertyChangedWithValue(value, "ValueText");
                }
            }
        }

        [DataSourceProperty]
        public string Reason
        {
            get { return _reason; }
            set
            {
                if (value != _reason)
                {
                    _reason = value;
                    OnPropertyChangedWithValue(value, "Reason");
                }
            }
        }

        /// <summary>How full this axis's bar is drawn, 0..1 - see the mixin's FillRatioFor.</summary>
        [DataSourceProperty]
        public float FillRatio
        {
            get { return _fillRatio; }
            set
            {
                if (value != _fillRatio)
                {
                    _fillRatio = value;
                    OnPropertyChangedWithValue(value, "FillRatio");
                }
            }
        }
    }
}
