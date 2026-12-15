using System;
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

        private MBBindingList<SmithRowVM> _smiths = new MBBindingList<SmithRowVM>();
        private MBBindingList<ActionRowVM> _actions = new MBBindingList<ActionRowVM>();
        private MBBindingList<MaterialRowVM> _materials = new MBBindingList<MaterialRowVM>();
        private MBBindingList<BlockedStackRowVM> _blockedStacks = new MBBindingList<BlockedStackRowVM>();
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
            ExecuteDisabledHint = new BasicTooltipViewModel(() => OverviewTextRenderer.ExecuteDisabledHint);
            ReplanHint = new BasicTooltipViewModel(() => OverviewTextRenderer.ReplanHint);
            CloseHint = new BasicTooltipViewModel(() => OverviewTextRenderer.CloseHint);

            Replan(string.Empty);
        }

        [DataSourceProperty] public string TitleText { get; }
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

        [DataSourceProperty]
        public string HeaderText
        {
            get { return _headerText; }
            set { Set(ref _headerText, value, "HeaderText"); }
        }

        /// <summary>The line above the buttons: stale / done / refused / empty-plan message.</summary>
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

        /// <summary>Replays the shown plan. Stale -> new plan, nothing executed; success -> lines per hero, plan rebuilt in place.</summary>
        private void RunConfirmed()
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
                _preview = SmithingRun.Preview(_connector, SmithingBehavior.CreateRunOptions(), _trace);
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
                    OverviewTextRenderer.StaminaHint, OnSmithSelected));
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

            CanExecute = !p.IsEmpty;
            StatusText = !string.IsNullOrEmpty(status) ? status : p.IsEmpty ? OverviewTextRenderer.EmptyPlan : string.Empty;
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

            var rows = new MBBindingList<ActionRowVM>();
            OverviewSmith smith = _presentation.Smiths.FirstOrDefault(s => s.HeroId == heroId);
            if (smith != null)
            {
                OverviewPhase? phase = null;
                foreach (OverviewActionGroup group in OverviewFormat.Group(smith.Actions))
                {
                    if (phase != group.Action.Phase)
                    {
                        phase = group.Action.Phase;
                        rows.Add(new ActionRowVM(true, OverviewTextRenderer.PhaseHeader(group.Action.Phase), string.Empty, string.Empty));
                    }

                    rows.Add(new ActionRowVM(false, OverviewTextRenderer.Action(group), OverviewTextRenderer.Reason(group.Action.ReasonKey),
                        OverviewTextRenderer.Cost(group.TotalStaminaCost)));
                }
            }

            Actions = rows;
            HasNoActions = rows.Count == 0;
            EmptyActionsText = _presentation.Smiths.Count == 0 ? OverviewTextRenderer.NoSmiths : OverviewTextRenderer.NoActionsForSmith;
        }
    }
}
