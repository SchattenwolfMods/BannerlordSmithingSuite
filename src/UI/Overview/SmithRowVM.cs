using System;
using SmithingSuite.Integration;
using TaleWorlds.Core.ViewModelCollection.ImageIdentifiers;
using TaleWorlds.Core.ViewModelCollection.Information;
using TaleWorlds.Library;

namespace SmithingSuite.UI.Overview
{
    /// <summary>One smith card of the row on top: name, stamina now / max -> after, counts. Click selects.</summary>
    public sealed class SmithRowVM : ViewModel
    {
        private readonly Action<SmithRowVM> _onSelected;
        private bool _isSelected;

        public string HeroId { get; }

        public SmithRowVM(string heroId, string name, CharacterImageIdentifierVM portrait, string staminaText, string countsText, string hintText, float fillNowRatio, float fillAfterRatio, Action<SmithRowVM> onSelected)
        {
            HeroId = heroId;
            NameText = name;
            Portrait = portrait;
            StaminaText = staminaText;
            CountsText = countsText;
            FillNowRatio = fillNowRatio;
            FillAfterRatio = fillAfterRatio;
            Hint = new BasicTooltipViewModel(() => hintText);
            _onSelected = onSelected;
        }

        [DataSourceProperty]
        public string NameText { get; }

        /// <summary>The hero's portrait next to the name.</summary>
        [DataSourceProperty]
        public CharacterImageIdentifierVM Portrait { get; }

        [DataSourceProperty]
        public string StaminaText { get; }

        [DataSourceProperty]
        public string CountsText { get; }

        /// <summary>Stamina now / maximum, 0..1: the pale bar behind.</summary>
        [DataSourceProperty]
        public float FillNowRatio { get; }

        /// <summary>Stamina after the plan / maximum, 0..1: the bar in front.</summary>
        [DataSourceProperty]
        public float FillAfterRatio { get; }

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
            ProofLog.Event("UI", "button", "SmithRow", "smith", NameText, "result", "selected");
            _onSelected(this);
        }
    }
}
