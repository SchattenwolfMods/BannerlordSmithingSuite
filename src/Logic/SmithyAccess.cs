namespace SmithingSuite.Logic
{
    /// <summary>How the Craft access gate came out (see <see cref="SmithyAccess.Decide"/>).</summary>
    public enum SmithyAccessKind
    {
        /// <summary>The player may use the smithy here.</summary>
        Allowed,

        /// <summary>The game denies smithy access; <see cref="SmithyAccessDecision.DisabledText"/> says why.</summary>
        Denied,

        /// <summary>There is no current settlement (for example the tutorial crafting screen).</summary>
        NoSettlement
    }

    /// <summary>Result of <see cref="SmithyAccess.Decide"/>.</summary>
    public sealed class SmithyAccessDecision
    {
        public SmithyAccessKind Kind { get; }

        /// <summary>The game's reason when <see cref="Kind"/> is Denied (may be empty); empty otherwise.</summary>
        public string DisabledText { get; }

        /// <summary>For Denied: true = show the entry greyed out with the reason, false = the game wants it hidden.</summary>
        public bool ShowDisabled { get; }

        internal SmithyAccessDecision(SmithyAccessKind kind, string disabledText, bool showDisabled)
        {
            Kind = kind;
            DisabledText = disabledText ?? string.Empty;
            ShowDisabled = showDisabled;
        }
    }

    /// <summary>
    /// The one place that turns the game's Craft access answer into a decision, so the town menu
    /// condition and the crafting-screen button cannot drift apart. Engine-free: the caller asks
    /// <c>SettlementAccessModel</c> and passes the answers in.
    /// </summary>
    public static class SmithyAccess
    {
        /// <param name="hasSettlement">A current settlement exists.</param>
        /// <param name="canDo">The model's "can the main hero do the Craft action" answer.</param>
        /// <param name="shouldDisable">The model's "show it disabled instead of hiding it" answer.</param>
        /// <param name="disabledText">The model's reason text (already resolved), or null.</param>
        public static SmithyAccessDecision Decide(bool hasSettlement, bool canDo, bool shouldDisable, string disabledText)
        {
            if (!hasSettlement)
            {
                return new SmithyAccessDecision(SmithyAccessKind.NoSettlement, string.Empty, true);
            }

            return canDo
                ? new SmithyAccessDecision(SmithyAccessKind.Allowed, string.Empty, false)
                : new SmithyAccessDecision(SmithyAccessKind.Denied, disabledText, shouldDisable);
        }
    }
}
