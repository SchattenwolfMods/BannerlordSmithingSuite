namespace SmithingSuite.Advisor
{
    /// <summary>
    /// The search space the shipped advisor uses: the scale steps <c>WeaponDesignAdvisorMixin</c> puts into its
    /// <see cref="PieceCatalogue"/>, and the default scale a freshly-catalogued piece (or a piece with no current
    /// scale) starts at. Single source of truth for the UI layer and <see cref="DesignSearch"/>.
    ///
    /// The engine exposes <c>WeaponDesignElement.ScalePercentage</c> as an arbitrary int with no
    /// clamp of its own (<c>TaleWorlds.Core.WeaponDesignElement.SetScale</c>), but vanilla's
    /// crafting UI does bound it: the piece grid's scale slider (SandBox
    /// <c>GUI/Prefabs/Crafting/CraftingPieceGrid.xml</c>, <c>SliderWidget MinValueInt="-10"
    /// MaxValueInt="10"</c>) feeds <c>WeaponDesignVM</c>'s size setters, which call
    /// <c>ScaleThePiece(type, 100 + value)</c> - so the player can only ever reach 90..110 %.
    /// Suggesting anything outside that range would be a design the player could not reproduce by
    /// hand. <see cref="ScaleSteps"/> therefore spans exactly the slider range in coarser (5 %)
    /// steps: coarse because every extra step multiplies the combinations, and the score
    /// moves smoothly enough with scale that finer steps would rarely change the winner (AC6, AC8
    /// of SPEC-SLICE8-UI.md). This type is deliberately engine-free (no <c>TaleWorlds.*</c>) so it stays part of the
    /// unit-tested Advisor layer, not the UI layer that only the game can compile.
    /// </summary>
    public static class AdvisorSearchPolicy
    {
        public static readonly int[] ScaleSteps = { 90, 95, 100, 105, 110 };

        public const int DefaultScalePercentage = 100;

        /// <summary>Among designs this many score points behind the best, the most valuable one is offered.</summary>
        public const float ValueWindow = 0.5f;

        /// <summary>
        /// The highest difficulty the search offers. No limit in free crafting unless the player ticked "craftable
        /// only"; with the tick or for a crafting order it is the game's "max difficulty of weapon that can be smithed
        /// without penalty" (DefaultSkillEffects, SmithingLevel), which is the crafting skill itself. Perks change
        /// neither that limit nor a design's difficulty. For an order without the tick it is a preference only: when
        /// no design within it fills the order, the least difficult one that does is set
        /// (<see cref="AdvisorPresentation.Decide"/>).
        /// </summary>
        public static int MaxDifficulty(bool onlyCraftable, bool forOrder, int skill) =>
            onlyCraftable || forOrder ? skill : int.MaxValue;
    }
}
