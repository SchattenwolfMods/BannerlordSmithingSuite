using System.Collections.Generic;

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

        public static void Reset()
        {
            ExcludedStacks.Clear();
            OverviewButtonLogged = false;
        }
    }
}
