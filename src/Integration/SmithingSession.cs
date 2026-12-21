using System.Collections.Generic;
using SmithingSuite.Logic;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// In-memory state shared by the Smithy overview window and the one-click town option: the
    /// weapon stacks the player left out (stack keys). Never saved;
    /// cleared when a campaign starts or loads (<see cref="SmithingBehavior"/>).
    /// </summary>
    public static class SmithingSession
    {
        public static HashSet<string> ExcludedStacks { get; } = new HashSet<string>();

        /// <summary>True once the crafting-screen button's "attached" line was logged in this session.</summary>
        public static bool OverviewButtonLogged { get; set; }

        /// <summary>True once the player confirmed spending reserve charcoal on a design (asked once per session, SPEC-SLICE17 D3).</summary>
        public static bool DesignReserveConfirmed { get; set; }

        /// <summary>
        /// True once the player confirmed a bulk smelt (Shift / Ctrl on the Smelt tab) in this game session, so later ones run
        /// without asking again (Slice 16, D3/D7). In memory only; deliberately not cleared by <see cref="Reset"/> (a campaign
        /// load does not make a new session).
        /// </summary>
        public static bool BulkSmeltConfirmed { get; set; }

        /// <summary>
        /// True once the player confirmed crafting by holding Enter in this game session (Slice 18, D5). In memory only; like
        /// <see cref="BulkSmeltConfirmed"/> deliberately not cleared by <see cref="Reset"/>.
        /// </summary>
        public static bool HoldCraftConfirmed { get; set; }

        /// <summary>A stack that is gone (smelted, sold) cannot stay left out: forget the keys no candidate has any more.</summary>
        public static void PruneExcluded(IEnumerable<SmeltCandidate> candidates)
        {
            ExcludedStackPruner.Prune(ExcludedStacks, candidates);
        }

        public static void Reset()
        {
            ExcludedStacks.Clear();
            OverviewButtonLogged = false;
            DesignReserveConfirmed = false;
        }
    }
}
