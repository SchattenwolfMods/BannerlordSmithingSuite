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

        /// <summary>The stack's modifier quality is at or above <see cref="SmeltGuardRules.ProtectFromQuality"/>.</summary>
        ProtectedQuality,

        /// <summary>The item value is at or above <see cref="SmeltGuardRules.MaxSmeltValue"/>.</summary>
        AboveValueLimit
    }

    /// <summary>
    /// From which modifier quality on a stack is kept from smelting. The numbers are the positions of the MCM dropdown
    /// (and so what MCM stores): do not reorder.
    /// </summary>
    public enum SmeltQualityProtection
    {
        Fine = 0,
        Masterwork = 1,
        Legendary = 2,
        None = 3
    }

    /// <summary>
    /// The configurable part of the smelt guards: the value limit, the quality from which stacks are kept and whether
    /// the player's own weapons are kept. The lock and not-merchandise rules are fixed. Immutable, so one instance can
    /// be shared by every phase of a run.
    /// </summary>
    public sealed class SmeltGuardRules
    {
        /// <summary>
        /// The strictest rules (Fine or better and own weapons kept, no value limit), for a caller that has none. Not
        /// the mod option's default: a smelt cannot be undone, so missing rules must never relax a protection.
        /// </summary>
        public static readonly SmeltGuardRules Default = new SmeltGuardRules(maxSmeltValue: 0);

        /// <summary>
        /// Stacks whose <see cref="SmeltCandidate.Value"/> is at or above this are not smelted.
        /// 0 (or any non-positive value) switches the limit off, so a bad config value can only
        /// ever disable the limit, never block every stack.
        /// </summary>
        public int MaxSmeltValue { get; }

        /// <summary>The mod option's default.</summary>
        public const SmeltQualityProtection DefaultQualityProtection = SmeltQualityProtection.Masterwork;

        /// <summary>From which quality on a stack is kept; always a defined value.</summary>
        public SmeltQualityProtection ProtectFromQuality { get; }

        /// <summary>True: weapons the player smithed are never smelted. False: the other rules decide.</summary>
        public bool KeepPlayerCrafted { get; }

        public SmeltGuardRules(int maxSmeltValue, SmeltQualityProtection protectFromQuality = SmeltQualityProtection.Fine,
            bool keepPlayerCrafted = true)
        {
            MaxSmeltValue = maxSmeltValue;
            // An unknown stored value (edited settings file) falls back to the most protective one.
            ProtectFromQuality = System.Enum.IsDefined(typeof(SmeltQualityProtection), protectFromQuality)
                ? protectFromQuality
                : SmeltQualityProtection.Fine;
            KeepPlayerCrafted = keepPlayerCrafted;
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
        /// <see cref="SmeltGuardRules.Default"/> (the strictest rules).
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

            if (candidate.IsPlayerCrafted && rules.KeepPlayerCrafted)
            {
                return SmeltBlockReason.PlayerCrafted;
            }

            if (candidate.IsNotMerchandise)
            {
                return SmeltBlockReason.NotMerchandise;
            }

            if (IsProtectedQuality(candidate.Quality, rules.ProtectFromQuality))
            {
                return SmeltBlockReason.ProtectedQuality;
            }

            var limit = rules.MaxSmeltValue;
            if (limit > 0 && candidate.Value >= limit)
            {
                return SmeltBlockReason.AboveValueLimit;
            }

            return SmeltBlockReason.None;
        }

        private static bool IsProtectedQuality(ItemQualityLevel quality, SmeltQualityProtection protection)
        {
            switch (protection)
            {
                case SmeltQualityProtection.None:
                    return false;
                case SmeltQualityProtection.Legendary:
                    return quality >= ItemQualityLevel.Legendary;
                case SmeltQualityProtection.Masterwork:
                    return quality >= ItemQualityLevel.Masterwork;
                default:
                    return quality >= ItemQualityLevel.Fine;
            }
        }
    }
}
