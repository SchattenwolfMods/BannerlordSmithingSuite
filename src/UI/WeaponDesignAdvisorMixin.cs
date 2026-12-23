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
using TaleWorlds.CampaignSystem;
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
    /// and, on a click, searches for the best design within the same template and sets it. It has no window:
    /// two buttons sit under vanilla's Undo/Redo (<c>Prefabs\AdvisorButtons.xml</c>), the numbers are in the tooltip
    /// and vanilla's own Undo takes a set design back.
    ///
    /// Two very different cost budgets share this class, per the spec's performance constraint:
    /// <list type="bullet">
    /// <item><see cref="OnRefresh"/> runs on every <c>WeaponDesignVM.RefreshItem()</c> call, which
    /// <c>GauntletCraftingScreen</c> may invoke every frame - it must stay cheap (read already
    /// engine-computed numbers, score them, short-circuit if nothing changed) and must never touch
    /// <c>Crafting.GenerateItem</c> or <see cref="DesignOptimizer"/>.</item>
    /// <item><see cref="ExecuteSuggestBest"/> runs only on the button click and is allowed to
    /// be expensive - it is the only place in this class permitted to run the optimizer.</item>
    /// </list>
    ///
    /// Fail-safe by construction (AC15): every public entry point is wrapped in try/catch and each distinct
    /// failure is logged once, mirroring <see cref="EngineDesignEvaluator"/>'s own failure logging - the
    /// vanilla crafting screen must keep working even if the game's <c>WeaponDesignVM</c> shape
    /// changes under this mixin in a future update.
    /// </summary>
    [ViewModelMixin("RefreshItem")]
    public sealed class WeaponDesignAdvisorMixin : BaseViewModelMixin<WeaponDesignVM>
    {
        private const string SuggestButtonId = "SmithingSuiteAdvisorSuggestButton";
        private const string ContextButtonId = "SmithingSuiteAdvisorContextButton";

        // Each distinct failure is logged once (not once per call) - RefreshItem can fire every frame, so a broken
        // mixin must not spam the log the same way EngineDesignEvaluator's own failures do not.
        // Deliberately an INSTANCE field, not static (code review FINDING 2, mirroring
        // EngineDesignEvaluator._hasLoggedFailure's own reasoning): a static flag would persist for
        // the whole game session across every crafting-screen open, so one benign first-frame exception
        // would hide a genuinely different failure an hour later.
        private readonly SeenMessages _loggedFailures = new SeenMessages();

        // Per screen, so the tooltip and the suggestion rate against the same numbers.
        private readonly EngineScoreReference _references = new EngineScoreReference();

        // Separate one-shot flags per message (not a single shared bool): OnRefresh can fire every
        // frame, and the "not yet ready" case legitimately happens on the very first tick or two
        // before Crafting.GetCurrentCraftedItemObject() has a real design to return - it must log
        // once so that state is visible, but must never fire again once the advisor has started
        // succeeding, and must not prevent the success line from ever logging.
        private bool _hasLoggedFirstSuccess;
        private bool _hasLoggedNotYetReady;

        // Root-cause fix (SPEC-SLICE4-5.md "Kontext"): WeaponDesignVM.CraftedItemObject is only ever
        // assigned in CraftingVM.ExecuteMainAction() - i.e. only after the player clicks the final
        // Craft button - so during design it was always null and the advisor never had data. The fix
        // reads the same private Crafting field vanilla's own WeaponDesignVM.RefreshStats() reads,
        // via reflection (WeaponDesignVM exposes no public accessor for it). The INSTANCE is never
        // cached: a weapon class change makes vanilla build a new Crafting and hand it to
        // WeaponDesignVM.OnCraftingLogicRefreshed, so a held reference would silently point at a
        // stale object (Suggest Best would write into it). It is resolved afresh on every use, and a failed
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

        // The last answer Suggest Best gave and the design it stands for; drives the enabled state and the tooltip.
        private readonly SuggestMemory _memory = new SuggestMemory();
        private bool _isBusy;
        private bool _hasLoggedHistoryUnreadable;

        private bool _advisorCanSuggest = true;
        // Static: the player's choice outlives the screen's view model; kept for this game session only.
        private static bool _advisorIsMounted;
        private BasicTooltipViewModel _advisorSuggestHint;
        private BasicTooltipViewModel _advisorContextHint;

        // The forging panel's usage selector; vanilla creates it once per design screen and only refills it.
        private SelectorVM<CraftingSecondaryUsageItemVM> _usageSelector;

        // Vanilla's Design History popup; vanilla creates it once per design screen.
        private CraftingHistoryVM _history;

        public WeaponDesignAdvisorMixin(WeaponDesignVM vm) : base(vm)
        {
            // Bridged once when the crafting screen (and this mixin) is constructed (code review
            // Slice 6 finding A): the player can reach this screen directly, without ever
            // clicking the town-menu option that was the only other Apply() call site, so
            // the scores in OnRefresh and ExecuteSuggestBest would otherwise keep
            // scoring against compiled defaults for the whole session. Deliberately NOT in
            // OnRefresh - that can run every frame (see class doc). Safe no-op if MCM has not
            // registered the page yet.
            SmithingSuiteMcmSettings.Apply();

            // Switching smith changes the skill (and thus the cap of a search) without
            // calling RefreshItem, so the button would otherwise keep the previous smith's answer until the next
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
                // Loading a design from the history sets the pieces after vanilla's last RefreshItem [V-BIN].
                _history = vm.CraftingHistory;
                if (_history != null)
                {
                    _history.PropertyChangedWithBoolValue += OnHistoryVisibilityChanged;
                }
            }

            // A newly unlocked part changes what a search can find without changing the design on screen.
            CampaignEvents.CraftingPartUnlockedEvent.AddNonSerializedListener(this, OnPartUnlocked);

            // One instance per button: the tooltip system calls the delegate at hover time, so it always shows the current state.
            AdvisorSuggestHint = Tooltip(() => AdvisorTextRenderer.SuggestTitle, AddSuggestRows);
            AdvisorContextHint = Tooltip(() => AdvisorTextRenderer.ContextTitle(CurrentContext()),
                tooltip => tooltip.Add(TextRow(AdvisorTextRenderer.ContextText(CurrentContext()))));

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

        /// <summary>The score of the design on screen, for the tooltip; null while there is no design to score.</summary>
        public WeaponScore LastScore { get; private set; }

        /// <summary>What the last click led to, or null before the first. Read-only; the rig scenario compares the design against it.</summary>
        public SuggestDecision LastDecision { get; private set; }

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

        /// <summary>False while asking again for the design on screen could not change the answer, or Undo could not be guaranteed.</summary>
        [DataSourceProperty]
        public bool AdvisorCanSuggest
        {
            get { return _advisorCanSuggest; }
            set
            {
                if (value != _advisorCanSuggest)
                {
                    _advisorCanSuggest = value;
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
            RefreshFromCurrentItem(force: false);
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
            if (_history != null)
            {
                _history.PropertyChangedWithBoolValue -= OnHistoryVisibilityChanged;
            }
            CampaignEvents.CraftingPartUnlockedEvent.ClearListeners(this);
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

        /// <summary>
        /// The history popup closed. After "Done" the loaded design is in place by now; after "Cancel" nothing changed
        /// and the re-score returns at once. It guards itself, so nothing can escape into vanilla's close call.
        /// </summary>
        private void OnHistoryVisibilityChanged(object sender, PropertyChangedWithBoolValueEventArgs e)
        {
            if (e.PropertyName == nameof(CraftingHistoryVM.IsVisible) && !e.Value)
            {
                RefreshFromCurrentItem(force: false);
            }
        }

        private void OnViewModelIntPropertyChanged(object sender, PropertyChangedWithIntValueEventArgs e)
        {
            if (e.PropertyName == nameof(WeaponDesignVM.CurrentHeroCraftingSkill))
            {
                // Forced re-score: this fires on a smith switch, where no piece changed. Cheap path
                // only (never the optimizer), like the context toggle.
                RefreshFromCurrentItem(force: true);
            }
        }

        private void OnPartUnlocked(CraftingPiece piece)
        {
            _memory.Clear();
            RefreshFromCurrentItem(force: true);
        }

        [DataSourceMethod]
        public void ExecuteToggleMountedContext()
        {
            try
            {
                AdvisorIsMounted = !AdvisorIsMounted;
                ProofLog.Event("ADVISOR", "action", "context", "button", ContextButtonId, "context", ContextName(CurrentContext()));
                // Context flips ScoreWeights.ForContext's axis weights - force a rescore even though
                // the design itself has not changed. Still just the cheap read-and-score path, never the optimizer.
                RefreshFromCurrentItem(force: true);
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
            }
        }

        /// <summary>
        /// One click: search for the best design and set it. The one entry point allowed to run
        /// <see cref="DesignOptimizer"/> - explicit user action
        /// only, never from <see cref="OnRefresh"/> (SPEC-SLICE4-5.md TODO 11). Guards against re-entry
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
            if (_isBusy)
            {
                return;
            }

            _isBusy = true;
            bool searching = true;
            bool applying = false;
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
                    LogNoSearch("all weights zero", "context", ContextName(context));
                    Say(AdvisorTextRenderer.AllWeightsZero);
                    return;
                }

                // The template comes from the LIVE Crafting, not from vm.CurrentCraftedWeaponTemplateId (T-0612): vanilla
                // updates that property only in RefreshValues, so after a direct class change it still names the OLD
                // template. Without a live Crafting there is nothing to optimize for.
                Crafting crafting = ResolveCrafting();
                if (string.IsNullOrEmpty(crafting?.CurrentCraftingTemplate?.StringId))
                {
                    LogNoSearch("no crafting");
                    Say(AdvisorTextRenderer.CraftingUnreadable);
                    return;
                }

                // The button is off then; never write a design that Undo could not take back.
                if (!IsHistoryReadable)
                {
                    LogNoSearch("undo history unreadable");
                    return;
                }

                DesignFingerprint live = ReadLiveDesign(crafting, vm.CurrentHeroCraftingSkill);
                SuggestDecision decision = Search(vm, crafting, live, context, weights);
                LastDecision = decision;
                searching = false;
                if (decision.Outcome == SuggestOutcome.Found)
                {
                    // In order mode the design was searched under the order's usage (see the search), so that one is selected.
                    applying = true;
                    bool set = SetDesign(vm, crafting, decision, ActiveOrder(vm)?.GetStatWeapon()?.WeaponDescriptionId ?? SelectedUsageId(crafting));
                    applying = false;
                    if (!set)
                    {
                        return;
                    }

                    live = ReadLiveDesign(crafting, vm.CurrentHeroCraftingSkill);
                }

                _memory.Remember(decision, live, context);
                UpdateCanSuggest(live);
                Say(AdvisorTextRenderer.Message(decision, UsageName(decision.UsageId)));
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
                // Later failures must not claim an unchanged design: SetDesign reports its own.
                if (searching)
                {
                    LogNoSearch("error: " + ex.Message);
                    Say(AdvisorTextRenderer.SearchFailed);
                }
                else if (applying)
                {
                    // Thrown outside SetDesign's own guard, before the first change to the design.
                    FailSet("unexpected error while applying", ex);
                }
            }
            finally
            {
                _isBusy = false;
            }
        }

        /// <summary>
        /// Searches the unlocked parts for the best design and decides what the click does. Changes nothing on screen.
        /// Capped at the SELECTED smith's crafting skill, not vm.MaxDifficulty (a constant 300):
        /// vanilla never blocks a harder design, but above skill it costs quality odds, so the
        /// optimizer goes above it only when nothing within it exists, and the message says so.
        /// </summary>
        private SuggestDecision Search(WeaponDesignVM vm, Crafting crafting, DesignFingerprint live, MountedContext context, ScoreWeights weights)
        {
            PieceCatalogue catalogue = BuildCatalogue(vm, live.TemplateId);
            if (catalogue.AvailablePieces.Count == 0)
            {
                LogNoSearch("no unlocked pieces");
                return new SuggestDecision(SuggestOutcome.NoUnlockedParts);
            }

            // In order mode the order's own usage is searched and only designs passing it count.
            CraftingOrder order = ActiveOrder(vm);
            string usageId = order == null ? live.UsageId : order.GetStatWeapon()?.WeaponDescriptionId;
            UsageCatalogueResult usage = UsageCatalogue.Restrict(catalogue,
                UsagePieceIds(crafting.CurrentCraftingTemplate, usageId), UsedSlots(crafting.CurrentCraftingTemplate));
            if (usage.MissingSlots.Count > 0)
            {
                LogNoSearch("no unlocked pieces for usage", "usage", usageId, "slots", string.Join(",", usage.MissingSlots));
                return new SuggestDecision(SuggestOutcome.NoPartsForUsage, missingSlots: usage.MissingSlots, usageId: usageId);
            }

            // Before the clock starts: measuring a weapon class the first time is not part of the search.
            ScoreReference reference = _references.For(usageId, crafting.GetCurrentCraftedItemObject());

            // The wall-clock guard (see ExecuteSuggestBest): owned here, not by
            // DesignOptimizer, so the optimizer stays a deterministic, engine-free, unit-tested
            // pure search and this UI-thread caller alone carries the timing dependency. Clamped
            // to >= 0 at this read site, mirroring SmithingSuiteConfig.SmeltStaminaSharePercent's
            // own clamp-at-the-read-site pattern - a corrupted or future bad config/save value
            // must not go negative, which would make ElapsedMilliseconds > timeBudgetMs trivially
            // true forever and silently disable the search on every call.
            var searchClock = Stopwatch.StartNew();
            int timeBudgetMs = Math.Max(0, SmithingSuiteConfig.AdvisorTimeBudgetMs);
            int evaluationBudget = SmithingSuiteConfig.AdvisorEvaluationBudget;
            var options = new OptimizerOptions(evaluationBudget, context, weights, reference, live.Skill,
                shouldAbort: () => searchClock.ElapsedMilliseconds > timeBudgetMs);
            var optimizer = new DesignOptimizer(new EngineDesignEvaluator(usageId, EngineDesignEvaluator.OrderCheck(order)));
            // The search starts from the design on screen, at its real sizes.
            DesignCandidate seed = live.ToCandidate();
            OptimizationResult result = optimizer.Optimize(seed, usage.Catalogue, options);

            LogIfAbortedOnTime(result, searchClock.ElapsedMilliseconds, timeBudgetMs, evaluationBudget);

            SuggestDecision decision = AdvisorPresentation.Decide(result, seed, live.Skill, forOrder: order != null);
            bool legal = decision.Outcome == SuggestOutcome.Found || decision.Outcome == SuggestOutcome.NothingBetter;
            ProofLog.Event("ADVISOR", "action", "suggest", "button", SuggestButtonId,
                "best_found", legal ? "yes" : "no",
                "outcome", decision.Outcome.ToString(),
                "score", legal ? ProofFormat.Number(result.Score.CombatTotal) : "-",
                "axes", legal ? AdvisorPresentation.ProofBreakdown(result.Score) : "-",
                "difficulty", legal ? result.BestDifficulty.ToString() : "-",
                "skill", live.Skill.ToString(),
                "evals", result.EvaluationsUsed.ToString(),
                "budget_exhausted", result.BudgetExhausted ? "yes" : "no",
                "context", ContextName(context),
                "seed", live.DescribePieces(),
                "usage", usageId ?? "-",
                "order", live.OrderKey ?? "-");
            return decision;
        }

        /// <summary>The proof-log line of a click that ends without a search result.</summary>
        private static void LogNoSearch(string reason, params string[] details)
        {
            ProofLog.Event("ADVISOR", new[] { "action", "suggest", "button", SuggestButtonId, "best_found", "no", "reason", reason }
                .Concat(details).ToArray());
        }

        /// <summary>One chat line; null says nothing. Guarded on its own: a failing message must not undo or hide the result.</summary>
        private void Say(string text)
        {
            try
            {
                if (text != null)
                {
                    InformationManager.DisplayMessage(new InformationMessage(text));
                }
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
            }
        }

        /// <summary>
        /// Sets the found design (SPEC-SLICE8-UI.md D7, D8) through vanilla's
        /// own public path - per slot <see cref="WeaponDesignVM.SwitchToPiece"/> (which resets the
        /// piece to 100 %) then <see cref="Crafting.ScaleThePiece"/>, mirroring vanilla's internal
        /// <c>SetDesignManually</c> - then <see cref="WeaponDesignVM.RefreshItem"/> and ONE
        /// <see cref="Crafting.UpdateHistory"/>, so a single vanilla Undo restores the previous
        /// design. Spends nothing (materials, gold and stamina are only touched by vanilla's Craft).
        /// No confirmation: it is reversible. Everything that can be checked is checked before the
        /// first change; if a vanilla call still throws, the previous design is put back, the failure
        /// is logged and shown, and the vanilla screen is left alone (SPEC-SLICE4-5.md AC15).
        /// </summary>
        /// <returns>False when the design was not set; the player has been told.</returns>
        private bool SetDesign(WeaponDesignVM vm, Crafting crafting, SuggestDecision decision, string usageId)
        {
            if (decision.Operations.Count == 0)
            {
                FailSet("the found design cannot be expressed as piece operations", null);
                return false;
            }

            var steps = new List<AppliedPiece>();
            foreach (ApplyOperation op in decision.Operations)
            {
                CraftingPiece piece = FindUnlockedPiece(vm, op);
                if (piece == null)
                {
                    FailSet("piece '" + op.PieceId + "' is not an unlocked piece of this design screen", null);
                    return false;
                }

                steps.Add(new AppliedPiece(piece, op.ScalePercentage));
            }

            List<AppliedPiece> before = ReadCurrentPieces(crafting);
            bool baselineRecorded = false;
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

                FailSet("vanilla call failed", ex, restored, baselineRecorded);
                return false;
            }

            // The design is set and in vanilla's history: a failing report must not reach the caller as a failed apply.
            try
            {
                // RefreshItem above already re-scored through OnRefresh; this only catches up if the crafted item was
                // not ready then (a no-op otherwise).
                RefreshFromCurrentItem(force: false);
                ProofLog.Event("ADVISOR", "action", "apply", "result", "ok", "pieces", steps.Count.ToString(),
                    "design", ReadLiveDesign(crafting, 0).DescribePieces());
                SmithingLog.Line("WeaponDesignAdvisorMixin: set the found design with " + steps.Count + " pieces");
                SmithingLog.Flush();
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
            }

            return true;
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

        /// <summary>Best-effort: puts the previous design back after a failed change; never throws. False when the restore itself failed.</summary>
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
                SmithingLog.Error("WeaponDesignAdvisorMixin: could not restore the design after a failed change - " + ex.Message);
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
        /// Reads Crafting's private history (no public accessor).
        /// </summary>
        private static void EnsureCurrentDesignRecorded(Crafting crafting, List<AppliedPiece> current)
        {
            WeaponDesign recorded = ReadRecordedDesign(crafting);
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
        /// False = vanilla's private design history cannot be read (field renamed or retyped), so one Undo could not be
        /// guaranteed to restore the previous design and nothing may be set.
        /// </summary>
        private static bool IsHistoryReadable
        {
            get
            {
                return HistoryField != null && HistoryIndexField != null && typeof(List<WeaponDesign>).IsAssignableFrom(HistoryField.FieldType)
                    && HistoryIndexField.FieldType == typeof(int);
            }
        }

        /// <summary>The design vanilla's history currently ends in; null = empty. Only with <see cref="IsHistoryReadable"/>.</summary>
        private static WeaponDesign ReadRecordedDesign(Crafting crafting)
        {
            // A null list (field present, not yet created) is an empty history.
            var history = HistoryField.GetValue(crafting) as List<WeaponDesign>;
            int index = (int)HistoryIndexField.GetValue(crafting);
            return history != null && index >= 0 && index < history.Count ? history[index] : null;
        }

        private void FailSet(string reason, Exception ex, bool designRestored = true, bool undoBaseline = true)
        {
            SmithingLog.Error("WeaponDesignAdvisorMixin: setting the found design failed, design " + (designRestored ? "left unchanged" : "NOT restored") + " - " + reason
                + (ex == null ? string.Empty : " (" + ex.GetType().Name + ": " + ex.Message + ")"));
            ProofLog.Event("ADVISOR", "action", "apply", "result", "failed", "restored", designRestored ? "yes" : "no", "reason", reason);
            RefreshFromCurrentItem(force: false);
            Say(designRestored ? AdvisorTextRenderer.SetFailed
                : undoBaseline ? AdvisorTextRenderer.SetFailedUndo : AdvisorTextRenderer.SetFailedCheck);
        }

        /// <summary>Turns the button off while the last answer still stands for <paramref name="live"/>, on otherwise.</summary>
        private void UpdateCanSuggest(DesignFingerprint live)
        {
            bool readable = IsHistoryReadable;
            if (!readable && !_hasLoggedHistoryUnreadable)
            {
                _hasLoggedHistoryUnreadable = true;
                SmithingLog.Error("WeaponDesignAdvisorMixin: Crafting._history/_currentHistoryIndex not readable - Suggest Best is off "
                    + "because one Undo could not be guaranteed to restore the previous design");
            }

            AdvisorCanSuggest = readable && !_memory.Recall(live, CurrentContext()).IsFinal;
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
        /// so after a design is set the same position can mean another usage.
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
        private void RefreshFromCurrentItem(bool force)
        {
            try
            {
                WeaponDesignVM vm = ViewModel;
                if (vm == null)
                {
                    return;
                }

                Crafting crafting = ResolveCrafting();
                DesignFingerprint live = ReadLiveDesign(crafting, vm.CurrentHeroCraftingSkill);
                bool changed = !live.Equals(_lastDesign);
                if (!force && !changed)
                {
                    return;
                }

                UpdateCanSuggest(live);

                WeaponStats stats = ReadCurrentWeaponStats(crafting, live.UsageId);
                if (stats == null)
                {
                    // No old numbers for a design that has none.
                    LastScore = null;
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
                    return;
                }

                MountedContext context = CurrentContext();
                ScoreWeights weights = ScoreWeights.ForContext(context);
                WeaponScore score = WeaponScorer.Score(stats, context, weights,
                    _references.For(live.UsageId, crafting.GetCurrentCraftedItemObject()));

                // Commit only now that a score was actually computed - see the comment on the
                // stats == null branch above for why an early-out must never reach this line.
                _lastDesign = live;
                LastScore = score;
                if (changed)
                {
                    ProofLog.Event("ADVISOR", "action", "rate", "template", live.TemplateId,
                        "blade", live.Blade.ToString(), "guard", live.Guard.ToString(),
                        "handle", live.Handle.ToString(), "pommel", live.Pommel.ToString(),
                        "skill", live.Skill.ToString(), "usage", live.UsageId ?? "-",
                        "score", ProofFormat.Number(score.CombatTotal),
                        "axes", AdvisorPresentation.ProofBreakdown(score));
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
            }
            catch (Exception ex)
            {
                LogFailureOnce(ex);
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
        /// yet another silently-empty tooltip.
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

                        pieces.Add(new DesignPiece(piece.StringId, pieceVm.PieceType, pieceVm.Tier, AdvisorSearchPolicy.DefaultScalePercentage));
                    }
                }
            }

            return new PieceCatalogue(templateId, pieces, AdvisorSearchPolicy.ScaleSteps);
        }

        /// <summary>
        /// The scoring context the player chose. The bound <see cref="AdvisorIsMounted"/> flag is the single source of
        /// truth for it, so every reader goes through here rather than repeating the ternary.
        /// </summary>
        private MountedContext CurrentContext()
        {
            return AdvisorIsMounted ? MountedContext.Mounted : MountedContext.OnFoot;
        }

        /// <summary>The proof log's word for a context.</summary>
        private static string ContextName(MountedContext context)
        {
            return context == MountedContext.Mounted ? "mounted" : "on-foot";
        }

        /// <summary>
        /// A vanilla tooltip with a title. A failure while filling it leaves what is there: the tooltip system calls the
        /// delegate on hover, outside every other guard of this class.
        /// </summary>
        private BasicTooltipViewModel Tooltip(Func<string> title, Action<List<TooltipProperty>> fill)
        {
            return new BasicTooltipViewModel(() =>
            {
                var tooltip = new List<TooltipProperty>();
                try
                {
                    tooltip.Add(new TooltipProperty(string.Empty, title(), 0, onlyShowWhenExtended: false, TooltipProperty.TooltipPropertyFlags.Title));
                    fill(tooltip);
                }
                catch (Exception ex)
                {
                    LogFailureOnce(ex);
                }

                return tooltip;
            });
        }

        private static TooltipProperty TextRow(string text)
        {
            return new TooltipProperty(string.Empty, text, 0, onlyShowWhenExtended: false, TooltipProperty.TooltipPropertyFlags.MultiLine);
        }

        /// <summary>The numbers of the design on screen, then what a click does or why the button is off.</summary>
        private void AddSuggestRows(List<TooltipProperty> tooltip)
        {
            MountedContext context = CurrentContext();
            foreach (AdvisorTooltipRow row in AdvisorPresentation.TooltipRows(LastScore))
            {
                tooltip.Add(new TooltipProperty(AdvisorTextRenderer.RowName(row, context), AdvisorTextRenderer.RowValue(row), 0));
            }

            if (tooltip.Count > 1)
            {
                tooltip.Add(new TooltipProperty(string.Empty, string.Empty, 0, onlyShowWhenExtended: false, TooltipProperty.TooltipPropertyFlags.DefaultSeperator));
            }

            WeaponDesignVM vm = ViewModel;
            DesignFingerprint live = ReadLiveDesign(ResolveCrafting(), vm == null ? 0 : vm.CurrentHeroCraftingSkill);
            SuggestDecision known = _memory.Recall(live, context);
            tooltip.Add(TextRow(AdvisorTextRenderer.ActionText(known, IsHistoryReadable, live.OrderKey != null, UsageName(known.UsageId))));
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
}
