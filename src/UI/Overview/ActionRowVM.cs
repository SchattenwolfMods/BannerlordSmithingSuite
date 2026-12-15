using TaleWorlds.Library;

namespace SmithingSuite.UI.Overview
{
    /// <summary>A row of the selected smith's action list: either a phase header or one (folded) action.</summary>
    public sealed class ActionRowVM : ViewModel
    {
        public ActionRowVM(bool isHeader, string text, string reasonText, string costText)
        {
            IsHeader = isHeader;
            IsAction = !isHeader;
            ActionText = text;
            ReasonText = reasonText;
            CostText = costText;
        }

        [DataSourceProperty]
        public bool IsHeader { get; }

        [DataSourceProperty]
        public bool IsAction { get; }

        /// <summary>The phase title for a header row, the verb and target for an action row.</summary>
        [DataSourceProperty]
        public string ActionText { get; }

        [DataSourceProperty]
        public string ReasonText { get; }

        [DataSourceProperty]
        public string CostText { get; }
    }
}
