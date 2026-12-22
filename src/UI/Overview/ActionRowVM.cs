using System;
using SmithingSuite.Integration;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;

namespace SmithingSuite.UI.Overview
{
    /// <summary>
    /// A row of the action list: a phase header, one (folded) action, or a left-out stack. A smelt row and a
    /// left-out row carry a checkbox. Rows are updated in place (<see cref="CopyFrom"/>) so the list keeps its scroll position.
    /// </summary>
    public sealed class ActionRowVM : ViewModel
    {
        private readonly Action<string> _onToggle;
        private string _toggleHintText = string.Empty;
        private bool _isHeader;
        private bool _isAction;
        private string _actionText = string.Empty;
        private string _reasonText = string.Empty;
        private string _costText = string.Empty;
        private bool _hasToggle;
        private bool _isIncluded;
        private bool _isPreparation;
        private string _stackKey;

        public ActionRowVM(bool isHeader, string text, string reasonText, string costText, Action<string> onToggle = null)
        {
            _onToggle = onToggle;
            _isHeader = isHeader;
            _isAction = !isHeader;
            _actionText = text;
            _reasonText = reasonText;
            _costText = costText;
            ToggleHint = new BasicTooltipViewModel(() => _toggleHintText);
        }

        /// <summary>Makes this row a checkbox row for <paramref name="stackKey"/>: ticked = in the plan, unticked = left out.</summary>
        public ActionRowVM WithToggle(string stackKey, bool isIncluded, string hintText)
        {
            _stackKey = stackKey;
            _hasToggle = true;
            _isIncluded = isIncluded;
            _toggleHintText = hintText;
            return this;
        }

        /// <summary>Marks the row as a preparation step (the charcoal refine that only feeds the smelts): shown indented.</summary>
        public ActionRowVM AsPreparation()
        {
            _isPreparation = true;
            return this;
        }

        public string StackKey
        {
            get { return _stackKey; }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel ToggleHint { get; }

        [DataSourceProperty]
        public bool IsHeader
        {
            get { return _isHeader; }
            private set { Set(ref _isHeader, value, "IsHeader"); }
        }

        [DataSourceProperty]
        public bool IsAction
        {
            get { return _isAction; }
            private set { Set(ref _isAction, value, "IsAction"); }
        }

        /// <summary>The phase title for a header row, the verb and target for an action row.</summary>
        [DataSourceProperty]
        public string ActionText
        {
            get { return _actionText; }
            private set { Set(ref _actionText, value, "ActionText"); }
        }

        [DataSourceProperty]
        public string ReasonText
        {
            get { return _reasonText; }
            private set
            {
                Set(ref _reasonText, value, "ReasonText");
                OnPropertyChangedWithValue(HasReason, "HasReason");
            }
        }

        [DataSourceProperty]
        public bool HasReason
        {
            get { return !string.IsNullOrEmpty(_reasonText); }
        }

        [DataSourceProperty]
        public string CostText
        {
            get { return _costText; }
            private set { Set(ref _costText, value, "CostText"); }
        }

        [DataSourceProperty]
        public bool HasToggle
        {
            get { return _hasToggle; }
            private set { Set(ref _hasToggle, value, "HasToggle"); }
        }

        /// <summary>True = the stack is in the plan (checkbox ticked).</summary>
        [DataSourceProperty]
        public bool IsIncluded
        {
            get { return _isIncluded; }
            private set { Set(ref _isIncluded, value, "IsIncluded"); }
        }

        /// <summary>True for the charcoal refine that only prepares the smelts of its group (SPEC-SLICE10 L7); the row is indented.</summary>
        [DataSourceProperty]
        public bool IsPreparation
        {
            get { return _isPreparation; }
            private set { Set(ref _isPreparation, value, "IsPreparation"); }
        }

        public void ExecuteToggle()
        {
            if (_onToggle != null && _stackKey != null)
            {
                ProofLog.Event("UI", "button", "StackToggle", "stack", _stackKey, "result", _isIncluded ? "left out" : "included");
                _onToggle(_stackKey);
            }
        }

        /// <summary>Takes over everything displayed by <paramref name="other"/> (the toggle callback stays this row's own).</summary>
        public void CopyFrom(ActionRowVM other)
        {
            _stackKey = other._stackKey;
            _toggleHintText = other._toggleHintText;
            IsHeader = other._isHeader;
            IsAction = other._isAction;
            ActionText = other._actionText;
            ReasonText = other._reasonText;
            CostText = other._costText;
            HasToggle = other._hasToggle;
            IsIncluded = other._isIncluded;
            IsPreparation = other._isPreparation;
        }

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
    }
}
