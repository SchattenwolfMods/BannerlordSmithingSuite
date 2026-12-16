using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;

namespace SmithingSuite.UI.Overview
{
    /// <summary>One material of the table: before, after, signed change.</summary>
    public sealed class MaterialRowVM : ViewModel
    {
        public MaterialRowVM(string name, string before, string after, string delta, int change, string hintText)
        {
            NameText = name;
            BeforeText = before;
            AfterText = after;
            DeltaText = delta;
            IsGain = change > 0;
            IsLoss = change < 0;
            IsUnchanged = change == 0;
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

        /// <summary>The change is shown in the status colour of its sign (PRINZIPIEN 6); the sign itself is part of <see cref="DeltaText"/>.</summary>
        [DataSourceProperty]
        public bool IsGain { get; }

        [DataSourceProperty]
        public bool IsLoss { get; }

        /// <summary>A material the plan leaves alone: the row is dimmed.</summary>
        [DataSourceProperty]
        public bool IsUnchanged { get; }

        [DataSourceProperty]
        public float RowAlpha
        {
            get { return IsUnchanged ? 0.5f : 1f; }
        }

        [DataSourceProperty]
        public BasicTooltipViewModel Hint { get; }
    }
}
