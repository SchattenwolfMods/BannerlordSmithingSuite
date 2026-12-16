using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Collects the actions a run's replay performed and folds them into the proof lines: one entry per
    /// smith and identical item/recipe, consecutive repeats of that smith counted as xN, with the smith's
    /// stamina before and after the group. Stamina is tracked from the run's own snapshot (start value minus
    /// the smith's flat cost per performed action), so nothing is read from the engine per action; the real
    /// before/after total per smith is the run report's.
    /// </summary>
    public sealed class ProofActionLog
    {
        /// <summary>One folded line.</summary>
        public sealed class Group
        {
            public bool IsSmelt;
            public string HeroName;
            public string What;
            public int Count;
            public int StaminaBefore;
            public int StaminaAfter;

            /// <summary>Why the refines of this group were made; null for smelts or when unknown.</summary>
            public RefineWhy Why;
        }

        private readonly Dictionary<string, int> _stamina = new Dictionary<string, int>();
        private readonly Dictionary<string, Group> _last = new Dictionary<string, Group>();
        private readonly List<Group> _groups = new List<Group>();

        public IReadOnlyList<Group> Groups => _groups;

        /// <summary>Smelts recorded so far.</summary>
        public int SmeltCount => Sum(true);

        /// <summary>Refines recorded so far.</summary>
        public int RefineCount => Sum(false);

        /// <summary>Stamina the recorded actions cost (the sum of the groups' before minus after, as in the SMELT/REFINE lines).</summary>
        public int StaminaSpent
        {
            get
            {
                int total = 0;
                foreach (Group group in _groups)
                {
                    total += group.StaminaBefore - group.StaminaAfter;
                }

                return total;
            }
        }

        private int Sum(bool smelts)
        {
            int total = 0;
            foreach (Group group in _groups)
            {
                if (group.IsSmelt == smelts)
                {
                    total += group.Count;
                }
            }

            return total;
        }

        /// <summary>Records one performed action of <paramref name="smith"/> (the snapshot it was planned with).</summary>
        public void Add(SmithSnapshot smith, bool isSmelt, string what, RefineWhy why = null)
        {
            int before;
            if (!_stamina.TryGetValue(smith.HeroId, out before))
            {
                before = smith.Stamina;
            }

            int after = before - (isSmelt ? smith.SmeltEnergyCost : smith.RefineEnergyCost);
            _stamina[smith.HeroId] = after;

            Group last;
            if (_last.TryGetValue(smith.HeroId, out last) && last.IsSmelt == isSmelt && last.What == what && SameWhy(last.Why, why))
            {
                last.Count++;
                last.StaminaAfter = after;
                return;
            }

            last = new Group { IsSmelt = isSmelt, HeroName = smith.Name, What = what, Count = 1, StaminaBefore = before, StaminaAfter = after, Why = why };
            _last[smith.HeroId] = last;
            _groups.Add(last);
        }

        private static bool SameWhy(RefineWhy a, RefineWhy b)
        {
            return a == null || b == null ? a == b : a.FoldKey == b.FoldKey;
        }

        public IEnumerable<string> Format(string timestamp)
        {
            foreach (Group group in _groups)
            {
                yield return ProofFormat.ActionGroup(timestamp, group.IsSmelt ? "SMELT" : "REFINE",
                    group.HeroName, group.What, group.Count, group.StaminaBefore, group.StaminaAfter, group.Why);
            }
        }
    }
}
