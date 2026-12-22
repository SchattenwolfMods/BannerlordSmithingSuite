using System.Linq;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ViewModelCollection;
using TaleWorlds.Core;
using TaleWorlds.Core.ViewModelCollection.ImageIdentifiers;

namespace SmithingSuite.UI.Overview
{
    /// <summary>A smith's portrait, built the way vanilla's HeroVM does it (the forge hero selector shows the same picture).</summary>
    internal static class HeroPortrait
    {
        /// <summary>An empty picture when the hero is not found, as vanilla's HeroVM does for no hero.</summary>
        public static CharacterImageIdentifierVM Of(string heroId)
        {
            Hero hero = Hero.AllAliveHeroes.FirstOrDefault(h => h.StringId == heroId);
            CharacterCode code = hero == null ? null : CampaignUIHelper.GetCharacterCode(hero.CharacterObject, false);
            return new CharacterImageIdentifierVM(code);
        }
    }
}
