using System;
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
        private readonly Action _onClose;

        private RunPreview _preview;
        private OverviewPresentation _presentation;
        private string _selectedHeroId;
        private string _shownHeroId;

        // Stack keys the player left out; lives only while the window is open (nothing is saved).
        private readonly HashSet<string> _excluded = new HashSet<string>();
        private string _firstReason = string.Empty;

        private MBBindingList<SmithRowVM> _smiths = new MBBindingList<SmithRowVM>();
        private MBBindingList<ActionRowVM> _actions = new MBBindingList<ActionRowVM>();
        private MBBindingList<MaterialRowVM> _materials = new MBBindingList<MaterialRowVM>();
        private MBBindingList<BlockedStackRowVM> _blockedStacks = new MBBindingList<BlockedStackRowVM>();
        private MBBindingList<ReasonLineVM> _reasons = new MBBindingList<ReasonLineVM>();
        private string _headerText = string.Empty;
        private string _statusText = string.Empty;
        private string _emptyActionsText = string.Empty;
        private string _blockedHeaderText = string.Empty;
        private string _emptyBlockedText = string.Empty;
        private bool _hasStatus;
        private bool _hasNoActions;
        private bool _hasNoBlocked;
        private bool _blockedExpanded = true;
        private bool _canExecute;

        public SmithyOverviewVM(ISmithingConnector connector, ISmithingTrace trace, string settlementName, Action onClose)
        {
            _connector = connector;
            _trace = trace;
            _settlementName = settlementName;
            _onClose = onClose;

            TitleText = OverviewTextRenderer.Title;
            ExplainText = OverviewTextRenderer.Explain;
            SmithsSectionText = OverviewTextRenderer.SectionSmiths;
            ActionsSectionText = OverviewTextRenderer.SectionActions;
            MaterialsSectionText = OverviewTextRenderer.SectionMaterials;
            ColMaterialText = OverviewTextRenderer.ColMaterial;
            ColBeforeText = OverviewTextRenderer.ColBefore;
            ColAfterText = OverviewTextRenderer.ColAfter;
            ColChangeText = OverviewTextRenderer.ColChange;
            ExecuteText = OverviewTextRenderer.ExecuteButton;
            ReplanText = OverviewTextRenderer.ReplanButton;
            CloseText = OverviewTextRenderer.CloseButton;
            HeaderHint = new BasicTooltipViewModel(() => OverviewTextRenderer.HeaderHint);
            BlockedHint = new BasicTooltipViewModel(() => OverviewTextRenderer.BlockedHint);
            ExecuteHint = new BasicTooltipViewModel(() => OverviewTextRenderer.ExecuteHint);
            ExecuteDisabledHint = new BasicTooltipViewModel(() => _firstReason.Length > 0 ? _firstReason : OverviewTextRenderer.ExecuteDisabledHint);
            ReplanHint = new BasicTooltipViewModel(() => OverviewTextRenderer.ReplanHint);
            CloseHint = new BasicTooltipViewModel(() => OverviewTextRenderer.CloseHint);

            Replan(string.Empty);
        }

        [DataSourceProperty] public string TitleText { get; }

        /// <summary>The line under the title: what the window does.</summary>
        [DataSourceProperty] public string ExplainText { get; }
        [DataSourceProperty] public string SmithsSectionText { get; }
        [DataSourceProperty] public string ActionsSectionText { get; }
        [DataSourceProperty] public string MaterialsSectionText { get; }
        [DataSourceProperty] public string ColMaterialText { get; }
        [DataSourceProperty] public string ColBeforeText { get; }
        [DataSourceProperty] public string ColAfterText { get; }
        [DataSourceProperty] public string ColChangeText { get; }
        [DataSourceProperty] public string ExecuteText { get; }
        [DataSourceProperty] public string ReplanText { get; }
        [DataSourceProperty] public string CloseText { get; }
        [DataSourceProperty] public BasicTooltipViewModel HeaderHint { get; }
        [DataSourceProperty] public BasicTooltipViewModel BlockedHint { get; }
        [DataSourceProperty] public BasicTooltipViewModel ExecuteHint { get; }

        /// <summary>Shown on the always-enabled wrapper around Execute: a disabled button gets no hover (see the prefab).</summary>
        [DataSourceProperty] public BasicTooltipViewModel ExecuteDisabledHint { get; }
        [DataSourceProperty] public BasicTooltipViewModel ReplanHint { get; }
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

        [DataSourceProperty]
        public MBBindingList<BlockedStackRowVM> BlockedStacks
        {
            get { return _blockedStacks; }
            set { Set(ref _blockedStacks, value, "BlockedStacks"); }
        }

        /// <summary>Why a phase has nothing planned (<see cref="PlanGapAnalyzer"/>), up to three lines, below <see cref="StatusText"/>.</summary>
        [DataSourceProperty]
        public MBBindingList<ReasonLineVM> Reasons
        {
            get { return _reasons; }
            set { Set(ref _reasons, value, "Reasons"); }
        }

        [DataSourceProperty]
        public string HeaderText
        {
            get { return _headerText; }
            set { Set(ref _headerText, value, "HeaderText"); }
        }

        /// <summary>The first line of the block above the buttons: stale / done / refused / empty-plan message.</summary>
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

        [DataSourceProperty]
        public bool HasStatus
        {
            get { return _hasStatus; }
            set { Set(ref _hasStatus, value, "HasStatus"); }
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

        [DataSourceProperty]
        public string BlockedHeaderText
        {
            get { return _blockedHeaderText; }
            set { Set(ref _blockedHeaderText, value, "BlockedHeaderText"); }
        }

        [DataSourceProperty]
        public bool BlockedExpanded
        {
            get { return _blockedExpanded; }
            set { Set(ref _blockedExpanded, value, "BlockedExpanded"); }
        }

        [DataSourceProperty]
        public string EmptyBlockedText
        {
            get { return _emptyBlockedText; }
            set { Set(ref _emptyBlockedText, value, "EmptyBlockedText"); }
        }

        [DataSourceProperty]
        public bool HasNoBlocked
        {
            get { return _hasNoBlocked; }
            set { Set(ref _hasNoBlocked, value, "HasNoBlocked"); }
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
            _onClose();
        }

        public void ExecuteReplan()
        {
            Replan(string.Empty);
        }

        public void ExecuteToggleBlocked()
        {
            BlockedExpanded = !BlockedExpanded;
            if (_presentation != null)
            {
                BlockedHeaderText = OverviewTextRenderer.SectionBlocked(_presentation.Blocked.Count, BlockedExpanded);
            }
        }

        /// <summary>
        /// Asks for confirmation (smelting cannot be undone, PRINZIPIEN section 4), then replays the
        /// shown plan. The stale check happens at execution, not here.
        /// </summary>
        public void ExecuteRun()
        {
            if (_preview == null || _presentation == null || !CanExecute)
            {
                return;
            }

            int smelts = 0;
            int refines = 0;
            foreach (OverviewSmith smith in _presentation.Smiths)
            {
                int smithSmelts = smith.Actions.Count(a => a.VerbKey == "Smelt");
                smelts += smithSmelts;
                refines += smith.Actions.Count - smithSmelts;
            }

            InformationManager.ShowInquiry(new InquiryData(
                OverviewTextRenderer.ConfirmTitle,
                OverviewTextRenderer.ConfirmText(smelts, refines),
                true, true,
                GameTexts.FindText("str_yes").ToString(), GameTexts.FindText("str_no").ToString(),
                RunConfirmed, null));
        }

        /// <summary>Replays the shown plan (what the confirmation's "Yes" calls). Stale -> new plan, nothing executed; success -> lines per hero, plan rebuilt in place.</summary>
        // Public as a test seam for the rig; it skips the confirmation dialog.
        public void RunConfirmed()
        {
            if (_preview == null || !CanExecute)
            {
                return;
            }

            string status;
            try
            {
                SmithingSuiteMcmSettings.Apply();
                SmithingLog.BeginRun(_settlementName);
                RunOutcome outcome = SmithingRun.Execute(_connector, _preview, SmithingBehavior.CreateRunOptions(), _trace);
                if (outcome.IsStale)
                {
                    status = OverviewTextRenderer.StatusStale;
                }
                else
                {
                    foreach (RunReportEntry entry in outcome.Report.Entries)
                    {
                        _connector.Report(SmithingBehavior.HeroSummaryMessage(entry), ReportTone.Positive);
                    }

                    status = outcome.Refused > 0 ? OverviewTextRenderer.StatusRefused(outcome.Refused) : OverviewTextRenderer.StatusDone;
                }
            }
            catch (Exception ex)
            {
                SmithingLog.Error("SmithyOverviewVM.ExecuteRun: run failed with an unexpected exception - " + ex);
                status = OverviewTextRenderer.StatusFailed;
            }
            finally
            {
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
                _excluded.RemoveWhere(key => _preview.Before.Candidates.All(c => c.StackKey != key));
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
            BlockedStacks = new MBBindingList<BlockedStackRowVM>();
            Reasons = new MBBindingList<ReasonLineVM>();
            _firstReason = string.Empty;
            _shownHeroId = null;
            HeaderText = string.Empty;
            BlockedHeaderText = string.Empty;
            HasNoActions = false;
            HasNoBlocked = false;
            CanExecute = false;
            StatusText = OverviewTextRenderer.StatusFailed;
        }

        private void Rebuild(string status)
        {
            OverviewPresentation p = _presentation;
            HeaderText = OverviewTextRenderer.Header(_settlementName, p.SmeltSharePercent);

            var smiths = new MBBindingList<SmithRowVM>();
            foreach (OverviewSmith smith in p.Smiths)
            {
                int smelts = smith.Actions.Count(a => a.VerbKey == "Smelt");
                smiths.Add(new SmithRowVM(smith.HeroId, smith.Name,
                    OverviewTextRenderer.Stamina(smith.StaminaNow, smith.StaminaMax, smith.StaminaAfter),
                    OverviewTextRenderer.Counts(smelts, smith.Actions.Count - smelts),
                    OverviewTextRenderer.StaminaHint(smith.StaminaNow, smith.StaminaMax, smith.StaminaAfter, smelts, smith.Actions.Count - smelts),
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
                    OverviewFormat.SignedDelta(m.After - m.Before), OverviewTextRenderer.MaterialHint));
            }

            Materials = materials;

            var blocked = new MBBindingList<BlockedStackRowVM>();
            foreach (OverviewBlocked b in p.Blocked)
            {
                blocked.Add(new BlockedStackRowVM(OverviewTextRenderer.Stack(b.StackName, b.Count, b.Quality), OverviewTextRenderer.BlockedReason(b.ReasonKey)));
            }

            BlockedStacks = blocked;
            BlockedHeaderText = OverviewTextRenderer.SectionBlocked(p.Blocked.Count, BlockedExpanded);
            EmptyBlockedText = OverviewTextRenderer.NoBlocked;
            HasNoBlocked = p.Blocked.Count == 0;

            var reasons = new MBBindingList<ReasonLineVM>();
            foreach (PlanGapReason reason in PlanGapAnalyzer.Analyze(_preview, _excluded, SmithingLog.Line))
            {
                reasons.Add(new ReasonLineVM(OverviewTextRenderer.GapReason(reason)));
            }

            Reasons = reasons;
            _firstReason = reasons.Count > 0 ? reasons[0].Text : string.Empty;
            CanExecute = !p.IsEmpty;
            StatusText = !string.IsNullOrEmpty(status) ? status : p.IsEmpty ? OverviewTextRenderer.EmptyPlan : string.Empty;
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
                        rows.Add(new ActionRowVM(true, OverviewTextRenderer.PhaseHeader(group.Action.Phase), string.Empty, string.Empty, OnToggleStack));
                    }

                    var row = new ActionRowVM(false, OverviewTextRenderer.Action(group), OverviewTextRenderer.Reason(group.Action.ReasonKey),
                        OverviewTextRenderer.Cost(group.TotalStaminaCost), OnToggleStack);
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

            rows.Add(new ActionRowVM(true, OverviewTextRenderer.SectionLeftOut(stacks.Count), string.Empty, string.Empty, OnToggleStack));
            foreach (SmeltCandidate stack in stacks)
            {
                rows.Add(new ActionRowVM(false, OverviewTextRenderer.Stack(stack.Name, stack.Count, stack.Quality), string.Empty, string.Empty, OnToggleStack)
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
