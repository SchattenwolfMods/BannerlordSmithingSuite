namespace SmithingSuite.Logic
{
    /// <summary>What the refine phase aims at (SPEC-SLICE15 D1).</summary>
    public enum RefineGoal
    {
        /// <summary>The behaviour before Slice 15: refine the highest reachable iron tier first.</summary>
        HighestTier,

        /// <summary>Raise the lowest iron tier below its target first; surplus then goes upward.</summary>
        Balanced
    }

    /// <summary>
    /// Goal, per-tier target (with curve), charcoal and Hardwood reserve for one run (SPEC-SLICE15 D1-D3, SPEC-SLICE19). Immutable.
    /// <see cref="HighestTier"/> (reserve 0) reproduces the plans of every earlier slice.
    /// </summary>
    public sealed class RefinePolicy
    {
        /// <summary>The pre-Slice-15 behaviour: highest tier first, no reserve.</summary>
        public static readonly RefinePolicy HighestTier = new RefinePolicy(RefineGoal.HighestTier, 0, 0);

        public RefineGoal Goal { get; }

        /// <summary>Bars wanted of each iron tier Iron1..Iron6 (Balanced only).</summary>
        public int TargetPerTier { get; }

        /// <summary>Charcoal no automatic action may take the stock below (both goals).</summary>
        public int CharcoalReserve { get; }

        /// <summary>Percent of the lower tier's target each tier keeps, 10..100 (SPEC-SLICE19); 100 = flat.</summary>
        public int TierCurvePercent { get; }

        /// <summary>Wood no automatic action may take the stock below (both goals, SPEC-SLICE19); wins over the charcoal reserve.</summary>
        public int HardwoodReserve { get; }

        /// <summary>Iron ore no automatic action may take the stock below (both goals, Slice 20); 0 = off.</summary>
        public int OreReserve { get; }

        public RefinePolicy(RefineGoal goal, int targetPerTier, int charcoalReserve, int tierCurvePercent = 100, int hardwoodReserve = 0, int oreReserve = 0)
        {
            Goal = goal;
            TargetPerTier = targetPerTier < 0 ? 0 : targetPerTier;
            CharcoalReserve = charcoalReserve < 0 ? 0 : charcoalReserve;
            TierCurvePercent = tierCurvePercent < 10 ? 10 : (tierCurvePercent > 100 ? 100 : tierCurvePercent);
            HardwoodReserve = hardwoodReserve < 0 ? 0 : hardwoodReserve;
            OreReserve = oreReserve < 0 ? 0 : oreReserve;
        }

        /// <summary>
        /// Bars wanted of iron tier <paramref name="tier"/> (1..6): round(base x (p/100)^(tier-1)), half away from zero.
        /// Integer arithmetic, so a flat curve (100) gives exactly <see cref="TargetPerTier"/> for every tier.
        /// </summary>
        public int TargetFor(int tier)
        {
            var steps = tier < FirstIronTier ? 0 : (tier > LastIronTier ? LastIronTier : tier) - 1;
            long numerator = TargetPerTier;
            long denominator = 1;
            for (var i = 0; i < steps; i++)
            {
                numerator *= TierCurvePercent;
                denominator *= 100;
            }

            return (int)((2 * numerator + denominator) / (2 * denominator));
        }

        public bool IsSameAs(RefinePolicy other)
        {
            return other != null
                && Goal == other.Goal
                && (Goal == RefineGoal.HighestTier || (TargetPerTier == other.TargetPerTier && TierCurvePercent == other.TierCurvePercent))
                && CharcoalReserve == other.CharcoalReserve
                && HardwoodReserve == other.HardwoodReserve
                && OreReserve == other.OreReserve;
        }

        /// <summary>The floors that only hold the reserves (charcoal, Hardwood); null when there is none (= no floors).</summary>
        internal MaterialStock ReserveFloors()
        {
            return CharcoalReserve > 0 || HardwoodReserve > 0 || OreReserve > 0 ? WithReserve(new MaterialStock()) : null;
        }

        /// <summary>Floors = target of every iron tier plus the reserves (SPEC-SLICE15 D6, SPEC-SLICE19).</summary>
        internal MaterialStock SurplusFloors()
        {
            var floors = WithReserve(new MaterialStock());
            for (var tier = FirstIronTier; tier <= LastIronTier; tier++)
            {
                floors.Set(tier, TargetFor(tier));
            }

            return floors;
        }

        internal const int FirstIronTier = 1;
        internal const int LastIronTier = 6;

        private MaterialStock WithReserve(MaterialStock floors)
        {
            floors.Set(RefineRouting.Charcoal, CharcoalReserve);
            floors.Set(RefineRouting.Wood, HardwoodReserve);
            floors.Set(RefineRouting.IronOre, OreReserve);
            return floors;
        }
    }
}
