using TaleWorlds.Library;

namespace SmithingSuite.UI.Overview
{
    /// <summary>One protected stack with the reason the guards keep it out of the plan.</summary>
    public sealed class BlockedStackRowVM : ViewModel
    {
        public BlockedStackRowVM(string stackText, string reasonText)
        {
            StackText = stackText;
            ReasonText = reasonText;
        }

        [DataSourceProperty]
        public string StackText { get; }

        [DataSourceProperty]
        public string ReasonText { get; }
    }
}
