using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;

namespace SmithingSuite.UI.Overview
{
    /// <summary>One material of the table: before, after, signed change.</summary>
    public sealed class MaterialRowVM : ViewModel
    {
        public MaterialRowVM(string name, string before, string after, string delta, string hintText)
        {
            NameText = name;
            BeforeText = before;
            AfterText = after;
            DeltaText = delta;
            Hint = new BasicTooltipViewModel(() => hintText);
        }

        [DataSourceProperty]
        public string NameText { get; }

        [DataSourceProperty]
        public string BeforeText { get; }

        [DataSourceProperty]
        public string AfterText { get; }

        [DataSourceProperty]
        public string DeltaText { get; }

        [DataSourceProperty]
        public BasicTooltipViewModel Hint { get; }
    }
}
