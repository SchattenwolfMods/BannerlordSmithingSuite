namespace SmithingSuite.Logic
{
    /// <summary>
    /// Engine-free mirror of vanilla <c>TaleWorlds.Core.ItemQuality</c>
    /// (<c>Poor, Inferior, Common, Fine, Masterwork, Legendary</c>), so the smithy overview
    /// can name a stack's quality without Logic referencing TaleWorlds.
    ///
    /// The members are declared in exactly the vanilla order, so the ordinals match and the
    /// connector may convert with a plain <c>(ItemQualityLevel)(int)modifier.ItemQuality</c> cast.
    /// It is deliberately NOT named
    /// <c>ItemQuality</c>: Integration files import both namespaces, and an identical simple name
    /// would make every unqualified use there ambiguous.
    /// </summary>
    public enum ItemQualityLevel
    {
        Poor,
        Inferior,

        /// <summary>Vanilla's quality for a stack without an item modifier.</summary>
        Common,

        Fine,
        Masterwork,
        Legendary
    }
}
