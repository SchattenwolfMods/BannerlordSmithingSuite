using System;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;

namespace SmithingSuite.UI.Overview
{
    /// <summary>One smith in the left list: name, stamina now / max -> after, counts. Click selects.</summary>
    public sealed class SmithRowVM : ViewModel
    {
        private readonly Action<SmithRowVM> _onSelected;
        private bool _isSelected;

        public string HeroId { get; }

        public SmithRowVM(string heroId, string name, string staminaText, string countsText, string hintText, Action<SmithRowVM> onSelected)
        {
            HeroId = heroId;
            NameText = name;
            StaminaText = staminaText;
            CountsText = countsText;
            Hint = new BasicTooltipViewModel(() => hintText);
            _onSelected = onSelected;
        }

        [DataSourceProperty]
        public string NameText { get; }

        [DataSourceProperty]
        public string StaminaText { get; }

        [DataSourceProperty]
        public string CountsText { get; }

        [DataSourceProperty]
        public BasicTooltipViewModel Hint { get; }

        [DataSourceProperty]
        public bool IsSelected
        {
            get { return _isSelected; }
            set
            {
                if (value != _isSelected)
                {
                    _isSelected = value;
                    OnPropertyChangedWithValue(value, "IsSelected");
                }
            }
        }

        public void ExecuteSelect()
        {
            _onSelected(this);
        }
    }
}
