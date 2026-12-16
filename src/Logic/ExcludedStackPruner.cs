using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Logic
{
    /// <summary>Engine-free rule for the session's left-out stack keys.</summary>
    public static class ExcludedStackPruner
    {
        /// <summary>A stack that is gone (smelted, sold) cannot stay left out: removes from <paramref name="excluded"/> the keys no candidate has any more.</summary>
        public static void Prune(ISet<string> excluded, IEnumerable<SmeltCandidate> candidates)
        {
            if (excluded.Count == 0)
            {
                return;
            }

            var live = new HashSet<string>(candidates.Select(c => c.StackKey));
            var stale = excluded.Where(key => !live.Contains(key)).ToList();
            foreach (string key in stale)
            {
                excluded.Remove(key);
            }
        }
    }
}
