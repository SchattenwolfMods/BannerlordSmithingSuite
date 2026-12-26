using System;
using SmithingSuite.Config;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;

namespace SmithingSuite.UI.Overview
{
    /// <summary>
    /// Data source of the Smithy overview. Holds display state only: the plan comes from
    /// <see cref="SmithingRun.Preview"/>, the rows from <see cref="OverviewPresentation"/>, and
    /// Execute replays exactly the shown preview (<see cref="SmithingRun.Execute(ISmithingConnector, RunPreview, SmithingRunOptions, ISmithingTrace)"/>).
    /// </summary>
    public sealed class SmithyOverviewVM : ViewModel
    {
        private readonly ISmithingConnector _connector;
        private readonly ISmithingTrace _trace;
        private readonly string _settlementName;
        private readonly Action<string> _onClose;

        private RunPreview _preview;
        private OverviewPresentation _presentation;
        private string _selectedHeroId;
        private string _shownHeroId;

        // Stack keys the player left out: the session store, shared with the one-click town option (nothing is saved).
        private readonly HashSet<string> _excluded = SmithingSession.ExcludedStacks;
        private string _firstReason = string.Empty;

        private MBBindingList<SmithRowVM> _smiths = new MBBindingList<SmithRowVM>();
        private MBBindingList<ActionRowVM> _actions = new MBBindingList<ActionRowVM>();
        private MBBindingList<MaterialRowVM> _materials = new MBBindingList<MaterialRowVM>();
        private string _headerText = string.Empty;
        private string _statusText = string.Empty;
        private string _emptyActionsText = string.Empty;
        private string _protectedText = string.Empty;
        private bool _hasStatus;
        private bool _hasNoActions;
        private int _smeltSharePercent;
        private int _smeltShareSaved;
        private string _smeltShareText = string.Empty;
        private string _planTitleText = string.Empty;
        private bool _canExecute;

        /// <summary>How many runs were started in this window, partial ones included (the crafting screen refreshes its hero data only after a run).</summary>
        public int RunCount { get; private set; }

        public SmithyOverviewVM(ISmithingConnector connector, ISmithingTrace trace, string settlementName, Action<string> onClose)
        {
            _connector = connector;
            _trace = trace;
            _settlementName = settlementName;
            _onClose = onClose;

            TitleText = OverviewTextRenderer.Title;
            SmithsSectionText = OverviewTextRenderer.SectionSmiths;
            PlanSubtitleText = OverviewTextRenderer.PlanSubtitle;
            WholePartyText = OverviewTextRenderer.WholeParty;
            MaterialsSectionText = OverviewTextRenderer.SectionMaterials;
            ColMaterialText = OverviewTextRenderer.ColMaterial;
            ColBeforeText = OverviewTextRenderer.ColBefore;
            ColAfterText = OverviewTextRenderer.ColAfter;
            ColChangeText = OverviewTextRenderer.ColChange;
            ExecuteText = OverviewTextRenderer.ExecuteButton;
            CloseText = OverviewTextRenderer.CloseButton;
            ExplainHint = new BasicTooltipViewModel(() => OverviewTextRenderer.Explain);
            SmeltShareHint = new BasicTooltipViewModel(() => OverviewTextRenderer.SmeltShareHint(_smeltSharePercent));
            PlanHint = new BasicTooltipViewModel(() => OverviewTextRenderer.PlanHint);
            WholePartyHint = new BasicTooltipViewModel(() => OverviewTextRenderer.WholePartyHint);
            BlockedHint = new BasicTooltipViewModel(() => OverviewTextRenderer.BlockedHint);
            ExecuteHint = new BasicTooltipViewModel(() => OverviewTextRenderer.ExecuteHint);
            ExecuteDisabledHint = new BasicTooltipViewModel(() => _firstReason.Length > 0 ? _firstReason : OverviewTextRenderer.ExecuteDisabledHint);
            CloseHint = new BasicTooltipViewModel(() => OverviewTextRenderer.CloseHint);

            // The slider starts at the effective setting (MCM page if registered, else the session config).
            SmithingSuiteMcmSettings.Apply();
            _smeltSharePercent = ClampPercent(SmithingSuiteConfig.SmeltStaminaSharePercent);
            _smeltShareSaved = _smeltSharePercent;
            _smeltShareText = OverviewTextRenderer.SmeltShare(_smeltSharePercent);

            Replan(string.Empty);
        }

        [DataSourceProperty] public string TitleText { get; }

        /// <summary>The title's hint: what the window does.</summary>
        [DataSourceProperty] public BasicTooltipViewModel ExplainHint { get; }
        [DataSourceProperty] public string SmithsSectionText { get; }
        [DataSourceProperty] public string PlanSubtitleText { get; }
        [DataSourceProperty] public string WholePartyText { get; }
        [DataSourceProperty] public string MaterialsSectionText { get; }
        [DataSourceProperty] public string ColMaterialText { get; }
        [DataSourceProperty] public string ColBeforeText { get; }
        [DataSourceProperty] public string ColAfterText { get; }
        [DataSourceProperty] public string ColChangeText { get; }
        [DataSourceProperty] public string ExecuteText { get; }
        [DataSourceProperty] public string CloseText { get; }

        /// <summary>The slider's hint: what the smelting share does (SPEC-SLICE10 S4).</summary>
        [DataSourceProperty] public BasicTooltipViewModel SmeltShareHint { get; }
        [DataSourceProperty] public BasicTooltipViewModel PlanHint { get; }
        [DataSourceProperty] public BasicTooltipViewModel WholePartyHint { get; }
        [DataSourceProperty] public BasicTooltipViewModel BlockedHint { get; }
        [DataSourceProperty] public BasicTooltipViewModel ExecuteHint { get; }

        /// <summary>Shown on the always-enabled wrapper around Execute: a disabled button gets no hover (see the prefab).</summary>
        [DataSourceProperty] public BasicTooltipViewModel ExecuteDisabledHint { get; }
        [DataSourceProperty] public BasicTooltipViewModel CloseHint { get; }

        [DataSourceProperty]
        public MBBindingList<SmithRowVM> Smiths
        {
            get { return _smiths; }
            set { Set(ref _smiths, value, "Smiths"); }
        }

        [DataSourceProperty]
        public MBBindingList<ActionRowVM> Actions
        {
            get { return _actions; }
            set { Set(ref _actions, value, "Actions"); }
        }

        [DataSourceProperty]
        public MBBindingList<MaterialRowVM> Materials
        {
            get { return _materials; }
            set { Set(ref _materials, value, "Materials"); }
        }

        /// <summary>The context line under the title: the settlement name.</summary>
        [DataSourceProperty]
        public string HeaderText
        {
            get { return _headerText; }
            set { Set(ref _headerText, value, "HeaderText"); }
        }

        /// <summary>The one status line under the plan (<see cref="OverviewFormat.StatusLine"/>).</summary>
        [DataSourceProperty]
        public string StatusText
        {
            get { return _statusText; }
            set
            {
                Set(ref _statusText, value, "StatusText");
                HasStatus = !string.IsNullOrEmpty(value);
            }
        }

        /// <summary>The plan panel takes over the space of the status panel while there is none.</summary>
        [DataSourceProperty]
        public int PlanPanelHeight
        {
            get { return _hasStatus ? 498 : 576; }
        }

        [DataSourceProperty]
        public bool HasStatus
        {
            get { return _hasStatus; }
            set
            {
                Set(ref _hasStatus, value, "HasStatus");
                OnPropertyChanged("PlanPanelHeight");
            }
        }

        [DataSourceProperty]
        public string EmptyActionsText
        {
            get { return _emptyActionsText; }
            set { Set(ref _emptyActionsText, value, "EmptyActionsText"); }
        }

        [DataSourceProperty]
        public bool HasNoActions
        {
            get { return _hasNoActions; }
            set { Set(ref _hasNoActions, value, "HasNoActions"); }
        }

        /// <summary>How many weapons the plan never smelts.</summary>
        [DataSourceProperty]
        public string ProtectedText
        {
            get { return _protectedText; }
            set { Set(ref _protectedText, value, "ProtectedText"); }
        }

        /// <summary>"Plan for {smith}", the header of the plan panel.</summary>
        [DataSourceProperty]
        public string PlanTitleText
        {
            get { return _planTitleText; }
            set { Set(ref _planTitleText, value, "PlanTitleText"); }
        }

        /// <summary>"Smelting first: N% of stamina", shown next to the slider.</summary>
        [DataSourceProperty]
        public string SmeltShareText
        {
            get { return _smeltShareText; }
            set { Set(ref _smeltShareText, value, "SmeltShareText"); }
        }

        /// <summary>
        /// The smelting share of each smith's stamina, 0-100 (the slider, two-way). A change writes the same setting as MCM's
        /// "Smelt Stamina Share" and plans again at once; the exclusions stay (SPEC-SLICE10 S2/S3). Saving happens when the window closes.
        /// </summary>
        [DataSourceProperty]
        public int SmeltSharePercent
        {
            get { return _smeltSharePercent; }
            set
            {
                int share = ClampPercent(value);
                if (share == _smeltSharePercent)
                {
                    return;
                }

                _smeltSharePercent = share;
                OnPropertyChangedWithValue(share, "SmeltSharePercent");
                SmeltShareText = OverviewTextRenderer.SmeltShare(share);
                ApplySmeltShare(share);
            }
        }

        /// <summary>False while the plan is empty: the Execute button is disabled and its hint says why.</summary>
        [DataSourceProperty]
        public bool CanExecute
        {
            get { return _canExecute; }
            set { Set(ref _canExecute, value, "CanExecute"); }
        }

        // OnPropertyChangedWithValue has typed overloads (bool, string) and a reference-type generic one.
        private void Set(ref bool field, bool value, string name)
        {
            if (field != value)
            {
                field = value;
                OnPropertyChangedWithValue(value, name);
            }
        }

        private void Set(ref string field, string value, string name)
        {
            if (field != value)
            {
                field = value;
                OnPropertyChangedWithValue(value, name);
            }
        }

        private void Set<T>(ref T field, T value, string name) where T : class
        {
            if (!ReferenceEquals(field, value))
            {
                field = value;
                OnPropertyChangedWithValue(value, name);
            }
        }

        public void ExecuteClose()
        {
            SaveSmeltShareIfChanged();
            _onClose("CloseButton");
        }

        /// <summary>Rig seam: moves the slider the way a drag does, through the bound property's setter.</summary>
        public void SetSmeltShare(int percent)
        {
            SmeltSharePercent = percent;
        }

        public override void OnFinalize()
        {
            // The Esc path and an engine pop never reach ExecuteClose.
            SaveSmeltShareIfChanged();
            base.OnFinalize();
        }

        private static int ClampPercent(int value)
        {
            return Math.Max(0, Math.Min(100, value));
        }

        private void ApplySmeltShare(int share)
        {
            SmithingSuiteConfig.SmeltStaminaSharePercent = share;
            Replan(string.Empty);
        }

        /// <summary>Saves the slider value once, if it moved since the window opened or since the last save.</summary>
        private void SaveSmeltShareIfChanged()
        {
            if (_smeltSharePercent == _smeltShareSaved)
            {
                return;
            }

            int oldShare = _smeltShareSaved;
            bool saved = false;
            _smeltShareSaved = _smeltSharePercent;
            try
            {
                saved = UserSettings.SetInGame(SmithingSuiteUserSettings.SmeltShare, _smeltSharePercent);
                SmithingLog.Line("SmithyOverviewVM: smelting share " + _smeltSharePercent + (saved ? "% saved" : "% not saved - it applies to this session only"));
            }
            catch (Exception ex)
            {
                SmithingLog.Error("SmithyOverviewVM: could not save the smelting share - " + ex);
            }

            // One line per window close, not per drag step.
            ProofLog.Event("SLIDER", "share", oldShare + "->" + _smeltSharePercent, "saved", saved ? "yes" : "no");
        }

        /// <summary>
        /// Replays the shown plan. A plan that smelts asks first (smelting cannot be undone, PRINZIPIEN
        /// section 4); a plan that only refines runs directly. The stale check happens at execution, not here.
        /// </summary>
        public void ExecuteRun()
        {
            if (_preview == null || _presentation == null || !CanExecute)
            {
                ProofLog.Event("UI", "button", "ExecuteButton", "result", "nothing to run");
                return;
            }

            string smelts = _presentation.PlannedSmelts.ToString();
            string refines = _presentation.PlannedRefines.ToString();
            if (!_presentation.NeedsConfirmation)
            {
                ProofLog.Event("UI", "button", "ExecuteButton", "result", "run without confirmation", "refines", refines);
                RunConfirmed();
                return;
            }

            InformationManager.ShowInquiry(new InquiryData(
                OverviewTextRenderer.ConfirmTitle,
                OverviewTextRenderer.ConfirmText(_presentation.PlannedSmelts, _presentation.PlannedRefines),
                true, true,
                GameTexts.FindText("str_yes").ToString(), GameTexts.FindText("str_no").ToString(),
                ConfirmedByPlayer, DeclinedByPlayer));
            ProofLog.Event("UI", "button", "ExecuteButton", "result", "confirm shown", "smelts", smelts, "refines", refines);
        }

        private void ConfirmedByPlayer()
        {
            ProofLog.Event("UI", "button", "ExecuteButton", "result", "confirmation answered yes");
            RunConfirmed();
        }

        private static void DeclinedByPlayer()
        {
            ProofLog.Event("UI", "button", "ExecuteButton", "result", "confirmation answered no");
        }

        /// <summary>Replays the shown plan (what the confirmation's "Yes" calls). Stale -> new plan, nothing executed; success -> one summary line, plan rebuilt in place.</summary>
        // Public as a test seam for the rig; it skips the confirmation dialog.
        public void RunConfirmed()
        {
            if (_preview == null || !CanExecute)
            {
                return;
            }

            string status = string.Empty;
            RunOutcome outcome = null;
            RunPreview proofPreview = _preview;
            bool failed = false;
            try
            {
                SmithingSuiteMcmSettings.Apply();
                SmithingLog.BeginRun(_settlementName);
                ProofLog.RunStart("window", _settlementName, proofPreview);
                // Counted before Execute: a run that throws half-way has still changed the party.
                RunCount++;
                outcome = SmithingRun.Execute(_connector, _preview, SmithingBehavior.CreateRunOptions(), _trace);
                if (outcome.IsStale)
                {
                    status = OverviewTextRenderer.StatusStale;
                }
                else
                {
                    SmithingBehavior.ReportRunSummary(_connector, outcome.Report);

                    status = outcome.Refused > 0 ? SmithingBehavior.RefusedRunMessage(outcome) : OverviewTextRenderer.StatusDone;
                }
            }
            catch (Exception ex)
            {
                SmithingLog.Error("SmithyOverviewVM.ExecuteRun: run failed with an unexpected exception - " + ex);
                failed = true;
                status = SmithingBehavior.RunFailedMessage();
            }
            finally
            {
                // The status line is the text the player sees; kept as the note only when nothing ran or the run failed.
                bool ranSomething = outcome != null && !outcome.IsStale && !outcome.Report.NothingHappened;
                // A null outcome means Execute threw: RUN-END says aborted and measures the party's stock.
                ProofLog.RunEnd(outcome, ProofFormat.RunEndReason(outcome, failed, false), ranSomething ? null : status, _connector);
                SmithingLog.EndRun();
            }

            Replan(status);
        }

        private void Replan(string status)
        {
            try
            {
                SmithingSuiteMcmSettings.Apply();
                SmithingLog.BeginRun(_settlementName);
                _preview = SmithingRun.Preview(_connector, SmithingBehavior.CreateRunOptions(), _trace, _excluded);
                // A stack that is gone (smelted, sold) cannot stay left out: forget its key.
                SmithingSession.PruneExcluded(_preview.Before.Candidates);
                _presentation = OverviewPresentation.From(_preview);
                Rebuild(status);
            }
            catch (Exception ex)
            {
                SmithingLog.Error("SmithyOverviewVM.Replan: planning failed - " + ex);
                ShowFailure();
            }
            finally
            {
                SmithingLog.EndRun();
            }
        }

        /// <summary>No plan to show: empty lists, nothing to execute, one failure line. Keeps the window closable.</summary>
        private void ShowFailure()
        {
            _preview = null;
            _presentation = null;
            Smiths = new MBBindingList<SmithRowVM>();
            Actions = new MBBindingList<ActionRowVM>();
            Materials = new MBBindingList<MaterialRowVM>();
            _firstReason = string.Empty;
            ProtectedText = string.Empty;
            _shownHeroId = null;
            HeaderText = _settlementName;
            PlanTitleText = string.Empty;
            HasNoActions = false;
            CanExecute = false;
            StatusText = SmithingBehavior.RunFailedMessage();
        }

        private void Rebuild(string status)
        {
            OverviewPresentation p = _presentation;
            HeaderText = _settlementName;

            var smiths = new MBBindingList<SmithRowVM>();
            foreach (OverviewSmith smith in p.Smiths)
            {
                int smelts = smith.Actions.Count(a => a.VerbKey == "Smelt");
                smiths.Add(new SmithRowVM(smith.HeroId, smith.Name, HeroPortrait.Of(smith.HeroId),
                    OverviewTextRenderer.Stamina(smith.StaminaNow, smith.StaminaMax, smith.StaminaAfter),
                    OverviewTextRenderer.Counts(smelts, smith.Actions.Count - smelts),
                    OverviewTextRenderer.StaminaHint(smith.StaminaNow, smith.StaminaMax, smith.StaminaAfter, smelts, smith.Actions.Count - smelts),
                    Ratio(smith.StaminaNow, smith.StaminaMax), Ratio(smith.StaminaAfter, smith.StaminaMax),
                    OnSmithSelected));
            }

            Smiths = smiths;
            if (_selectedHeroId == null || smiths.All(s => s.HeroId != _selectedHeroId))
            {
                // Default to the first smith that has something to do, else the first one.
                OverviewSmith first = p.Smiths.FirstOrDefault(s => s.Actions.Count > 0) ?? p.Smiths.FirstOrDefault();
                _selectedHeroId = first != null ? first.HeroId : null;
            }

            ShowActionsOf(_selectedHeroId);

            var materials = new MBBindingList<MaterialRowVM>();
            foreach (OverviewMaterial m in p.Materials)
            {
                materials.Add(new MaterialRowVM(OverviewTextRenderer.MaterialName(m.Ordinal), m.Before.ToString(), m.After.ToString(),
                    OverviewFormat.SignedDelta(m.After - m.Before), m.After - m.Before, OverviewTextRenderer.MaterialHint));
            }

            Materials = materials;

            ProtectedText = OverviewTextRenderer.ProtectedCount(p.ProtectedWeapons);

            // Reasons come in rule order; the window shows the first one.
            PlanGapReason top = PlanGapAnalyzer.Analyze(_preview, _excluded, SmithingLog.Line).FirstOrDefault();
            _firstReason = top != null ? OverviewTextRenderer.GapReason(top) : string.Empty;
            CanExecute = !p.IsEmpty;
            StatusText = OverviewFormat.StatusLine(status, _firstReason, p.IsEmpty, OverviewTextRenderer.EmptyPlan);
        }

        /// <summary>Leaves a stack out of the plan or brings it back, then plans again (the planner keeps charcoal consistent).</summary>
        private void OnToggleStack(string stackKey)
        {
            if (!_excluded.Remove(stackKey))
            {
                _excluded.Add(stackKey);
            }

            Replan(string.Empty);
        }

        private static float Ratio(int value, int max)
        {
            return max <= 0 ? 0f : Math.Max(0f, Math.Min(1f, (float)value / max));
        }

        private void OnSmithSelected(SmithRowVM row)
        {
            _selectedHeroId = row.HeroId;
            ShowActionsOf(row.HeroId);
        }

        private void ShowActionsOf(string heroId)
        {
            if (_presentation == null)
            {
                return;
            }

            foreach (SmithRowVM row in Smiths)
            {
                row.IsSelected = row.HeroId == heroId;
            }

            var rows = new List<ActionRowVM>();
            OverviewSmith smith = _presentation.Smiths.FirstOrDefault(s => s.HeroId == heroId);
            bool leftOutAdded = false;
            if (smith != null)
            {
                OverviewPhase? phase = null;
                int phaseNumber = 0;
                foreach (OverviewActionGroup group in OverviewFormat.Group(smith.Actions))
                {
                    if (phase != group.Action.Phase)
                    {
                        if (!leftOutAdded && group.Action.Phase != OverviewPhase.Smelt)
                        {
                            // Directly after the Smelting phase (or where it would be), before Refining.
                            AddLeftOutRows(rows);
                            leftOutAdded = true;
                        }

                        phase = group.Action.Phase;
                        rows.Add(new ActionRowVM(true, OverviewTextRenderer.PhaseHeader(group.Action.Phase, ++phaseNumber), OnToggleStack));
                    }

                    var row = new ActionRowVM(false, OverviewTextRenderer.Action(group), OnToggleStack);
                    if (group.Action.ReasonKey == OverviewPresentation.CharcoalForSmeltingKey)
                    {
                        // The charcoal refine that only feeds the smelts of this group: a subordinate step (SPEC-SLICE10 L7).
                        row.AsPreparation();
                    }
                    if (group.Action.StackKey != null)
                    {
                        row.WithToggle(group.Action.StackKey, true, OverviewTextRenderer.ToggleHint);
                    }

                    rows.Add(row);
                }
            }

            if (!leftOutAdded)
            {
                AddLeftOutRows(rows);
            }

            ReplaceActions(rows, heroId);
            PlanTitleText = smith == null ? string.Empty : OverviewTextRenderer.PlanTitle(smith.Name);
            HasNoActions = rows.Count == 0;
            EmptyActionsText = _presentation.Smiths.Count == 0 ? OverviewTextRenderer.NoSmiths : OverviewTextRenderer.NoActionsForSmith;
        }

        /// <summary>The "Left out" section: one row per left-out stack, from the VM's own set (the plan no longer holds them).</summary>
        private void AddLeftOutRows(List<ActionRowVM> rows)
        {
            List<SmeltCandidate> stacks = _preview.Before.Candidates.Where(c => _excluded.Contains(c.StackKey)).ToList();
            if (stacks.Count == 0)
            {
                return;
            }

            rows.Add(new ActionRowVM(true, OverviewTextRenderer.SectionLeftOut(stacks.Count), OnToggleStack));
            foreach (SmeltCandidate stack in stacks)
            {
                rows.Add(new ActionRowVM(false, OverviewTextRenderer.Stack(stack.Name, stack.Count, stack.Quality), OnToggleStack)
                    .WithToggle(stack.StackKey, false, OverviewTextRenderer.ToggleHintLeftOut));
            }
        }

        /// <summary>
        /// Shows <paramref name="rows"/>. For the same smith the existing row view models are updated in place and only the
        /// tail is added or removed, so the list's scroll position survives a toggle; another smith gets a fresh list.
        /// </summary>
        private void ReplaceActions(List<ActionRowVM> rows, string heroId)
        {
            if (_shownHeroId == heroId && Actions.Count > 0)
            {
                int shared = Math.Min(Actions.Count, rows.Count);
                for (int i = 0; i < shared; i++)
                {
                    Actions[i].CopyFrom(rows[i]);
                }

                while (Actions.Count > rows.Count)
                {
                    Actions.RemoveAt(Actions.Count - 1);
                }

                for (int i = shared; i < rows.Count; i++)
                {
                    Actions.Add(rows[i]);
                }

                return;
            }

            var fresh = new MBBindingList<ActionRowVM>();
            foreach (ActionRowVM row in rows)
            {
                fresh.Add(row);
            }

            Actions = fresh;
            _shownHeroId = heroId;
        }
    }
}
