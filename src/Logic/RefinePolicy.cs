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
    /// Goal, per-tier target and charcoal reserve for one run (SPEC-SLICE15 D1-D3). Immutable.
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

        public RefinePolicy(RefineGoal goal, int targetPerTier, int charcoalReserve)
        {
            Goal = goal;
            TargetPerTier = targetPerTier < 0 ? 0 : targetPerTier;
            CharcoalReserve = charcoalReserve < 0 ? 0 : charcoalReserve;
        }

        public bool IsSameAs(RefinePolicy other)
        {
            return other != null
                && Goal == other.Goal
                && (Goal == RefineGoal.HighestTier || TargetPerTier == other.TargetPerTier)
                && CharcoalReserve == other.CharcoalReserve;
        }

        /// <summary>The floors that only hold the charcoal reserve; null when there is none (= no floors).</summary>
        internal MaterialStock ReserveFloors()
        {
            return CharcoalReserve > 0 ? WithReserve(new MaterialStock()) : null;
        }

        /// <summary>Floors = target for every iron tier plus the charcoal reserve (SPEC-SLICE15 D6).</summary>
        internal MaterialStock SurplusFloors()
        {
            var floors = WithReserve(new MaterialStock());
            for (var tier = FirstIronTier; tier <= LastIronTier; tier++)
            {
                floors.Set(tier, TargetPerTier);
            }

            return floors;
        }

        internal const int FirstIronTier = 1;
        internal const int LastIronTier = 6;

        private MaterialStock WithReserve(MaterialStock floors)
        {
            floors.Set(RefineRouting.Charcoal, CharcoalReserve);
            return floors;
        }
    }
}
