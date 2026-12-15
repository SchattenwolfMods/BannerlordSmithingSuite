using System.Collections.Generic;
using System.Linq;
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

        /// <summary>A stack that is gone (smelted, sold) cannot stay left out: forget the keys no candidate has any more.</summary>
        public static void PruneExcluded(IEnumerable<SmeltCandidate> candidates)
        {
            var live = new HashSet<string>(candidates.Select(c => c.StackKey));
            ExcludedStacks.RemoveWhere(key => !live.Contains(key));
        }

        public static void Reset()
        {
            ExcludedStacks.Clear();
            OverviewButtonLogged = false;
        }
    }
}
