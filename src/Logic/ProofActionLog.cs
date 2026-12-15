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
        }

        private readonly Dictionary<string, int> _stamina = new Dictionary<string, int>();
        private readonly Dictionary<string, Group> _last = new Dictionary<string, Group>();
        private readonly List<Group> _groups = new List<Group>();

        public IReadOnlyList<Group> Groups => _groups;

        /// <summary>Records one performed action of <paramref name="smith"/> (the snapshot it was planned with).</summary>
        public void Add(SmithSnapshot smith, bool isSmelt, string what)
        {
            int before;
            if (!_stamina.TryGetValue(smith.HeroId, out before))
            {
                before = smith.Stamina;
            }

            int after = before - (isSmelt ? smith.SmeltEnergyCost : smith.RefineEnergyCost);
            _stamina[smith.HeroId] = after;

            Group last;
            if (_last.TryGetValue(smith.HeroId, out last) && last.IsSmelt == isSmelt && last.What == what)
            {
                last.Count++;
                last.StaminaAfter = after;
                return;
            }

            last = new Group { IsSmelt = isSmelt, HeroName = smith.Name, What = what, Count = 1, StaminaBefore = before, StaminaAfter = after };
            _last[smith.HeroId] = last;
            _groups.Add(last);
        }

        public IEnumerable<string> Format(string timestamp)
        {
            foreach (Group group in _groups)
            {
                yield return ProofFormat.ActionGroup(timestamp, group.IsSmelt ? "SMELT" : "REFINE",
                    group.HeroName, group.What, group.Count, group.StaminaBefore, group.StaminaAfter);
            }
        }
    }
}
