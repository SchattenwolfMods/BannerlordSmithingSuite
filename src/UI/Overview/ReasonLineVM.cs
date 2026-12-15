using TaleWorlds.Library;

namespace SmithingSuite.UI.Overview
{
    /// <summary>One line of the reasons block above the buttons (why a phase has nothing planned).</summary>
    public sealed class ReasonLineVM : ViewModel
    {
        public ReasonLineVM(string text)
        {
            Text = text;
        }

        [DataSourceProperty]
        public string Text { get; }
    }
}
