namespace SmithingSuite.Logic
{
    /// <summary>
    /// Why <see cref="SmeltGuard"/> refuses to smelt a stack. Ordered by check precedence: when several apply, the
    /// first one in this order is reported, so the stated reason is stable and the strongest protection signal (the
    /// player's own lock) wins.
    /// </summary>
    public enum SmeltBlockReason
    {
        /// <summary>Not blocked - the stack may be smelted.</summary>
        None,

        /// <summary>The player locked the stack in the inventory.</summary>
        Locked,

        /// <summary>Merchants never sell this item (prize, noble or special weapon).</summary>
        NotMerchandise,

        /// <summary>The item's base value is above <see cref="SmeltGuardRules.MaxSmeltValue"/>.</summary>
        AboveValueLimit
    }

    /// <summary>
    /// The configurable part of the smelt rule: the value limit. The lock and not-merchandise rules are fixed. Quality
    /// and who smithed a weapon play no part. Immutable, so one instance can be shared by every phase of a run.
    /// </summary>
    public sealed class SmeltGuardRules
    {
        /// <summary>The mod option's default.</summary>
        public const int DefaultMaxSmeltValue = 10000;

        /// <summary>
        /// The rules with the default limit, for a caller that has none: a smelt cannot be undone, so missing rules
        /// must never mean "no value limit".
        /// </summary>
        public static readonly SmeltGuardRules Default = new SmeltGuardRules(DefaultMaxSmeltValue);

        /// <summary>
        /// Stacks whose <see cref="SmeltCandidate.Value"/> is above this are not smelted. 0 (or any non-positive
        /// value) means no value limit, so a bad config value can only ever disable the limit, never block every stack.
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
        /// <see cref="SmeltGuardRules.Default"/>.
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

            rules = rules ?? SmeltGuardRules.Default;
            if (candidate.IsLocked)
            {
                return SmeltBlockReason.Locked;
            }

            if (candidate.IsNotMerchandise)
            {
                return SmeltBlockReason.NotMerchandise;
            }

            var limit = rules.MaxSmeltValue;
            if (limit > 0 && candidate.Value > limit)
            {
                return SmeltBlockReason.AboveValueLimit;
            }

            return SmeltBlockReason.None;
        }
    }
}
