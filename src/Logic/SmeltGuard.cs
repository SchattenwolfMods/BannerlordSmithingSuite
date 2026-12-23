namespace SmithingSuite.Logic
{
    /// <summary>
    /// Why <see cref="SmeltGuard"/> refuses to smelt a stack (SPEC-SLICE7 D). Ordered by check
    /// precedence: when several apply, the first one in this order is reported, so the stated
    /// reason is stable and the strongest protection signal (the player's own lock) wins.
    /// </summary>
    public enum SmeltBlockReason
    {
        /// <summary>Not blocked - the stack may be smelted.</summary>
        None,

        /// <summary>The player locked the stack in the inventory.</summary>
        Locked,

        /// <summary>The player smithed this item.</summary>
        PlayerCrafted,

        /// <summary>Merchants never sell this item (prize, noble or special weapon).</summary>
        NotMerchandise,

        /// <summary>The stack's modifier quality is <c>Fine</c>, <c>Masterwork</c> or <c>Legendary</c>.</summary>
        QualityFineOrBetter,

        /// <summary>The item value is at or above <see cref="SmeltGuardRules.MaxSmeltValue"/>.</summary>
        AboveValueLimit
    }

    /// <summary>
    /// The configurable part of the smelt guards. Only the value limit is configurable (D3): the
    /// lock, player-crafted, not-merchandise and <c>Fine</c>+ rules are fixed because the request says "never".
    /// Immutable, so one instance can be shared by every phase of a run.
    /// </summary>
    public sealed class SmeltGuardRules
    {
        /// <summary>Rules with the value limit switched off - the MCM default.</summary>
        public static readonly SmeltGuardRules Default = new SmeltGuardRules(maxSmeltValue: 0);

        /// <summary>
        /// Stacks whose <see cref="SmeltCandidate.Value"/> is at or above this are not smelted.
        /// 0 (or any non-positive value) switches the limit off, so a bad config value can only
        /// ever disable the limit, never block every stack.
        /// </summary>
        public int MaxSmeltValue { get; }

        public SmeltGuardRules(int maxSmeltValue)
        {
            MaxSmeltValue = maxSmeltValue;
        }
    }

    /// <summary>
    /// The single decision point for "may this stack be smelted at all" (SPEC-SLICE7 D). Pure and
    /// engine-free; <see cref="SmeltPlanner"/> uses it to filter, and the trace/UI use it to show
    /// the block list, so planner and display can never disagree about a reason.
    /// </summary>
    public static class SmeltGuard
    {
        /// <summary>
        /// Returns the first reason that blocks <paramref name="candidate"/>, or
        /// <see cref="SmeltBlockReason.None"/>. A null <paramref name="rules"/> means
        /// <see cref="SmeltGuardRules.Default"/> (no value limit); the fixed rules always apply.
        /// </summary>
        public static SmeltBlockReason Evaluate(SmeltCandidate candidate, SmeltGuardRules rules)
        {
            if (candidate == null)
            {
                // Nothing to smelt - but "None" would read as "allowed"; there is no better reason
                // in the closed enum, and the planner never passes null, so treat it as locked
                // (the conservative answer: never smelt what cannot be identified).
                return SmeltBlockReason.Locked;
            }

            if (candidate.IsLocked)
            {
                return SmeltBlockReason.Locked;
            }

            if (candidate.IsPlayerCrafted)
            {
                return SmeltBlockReason.PlayerCrafted;
            }

            if (candidate.IsNotMerchandise)
            {
                return SmeltBlockReason.NotMerchandise;
            }

            if (candidate.Quality >= ItemQualityLevel.Fine)
            {
                return SmeltBlockReason.QualityFineOrBetter;
            }

            var limit = (rules ?? SmeltGuardRules.Default).MaxSmeltValue;
            if (limit > 0 && candidate.Value >= limit)
            {
                return SmeltBlockReason.AboveValueLimit;
            }

            return SmeltBlockReason.None;
        }
    }
}
