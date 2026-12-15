using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Adjacent identical actions of one smith folded into one row ("Refine ... x10"), so a long
    /// plan stays readable. <see cref="Action"/> is the first of the run.
    /// </summary>
    public sealed class OverviewActionGroup
    {
        public OverviewAction Action { get; }
        public int Count { get; }
        public int TotalStaminaCost { get; }

        public OverviewActionGroup(OverviewAction action, int count, int totalStaminaCost)
        {
            Action = action;
            Count = count;
            TotalStaminaCost = totalStaminaCost;
        }
    }

    /// <summary>Engine-free number and grouping helpers for the overview rows (unit-tested).</summary>
    public static class OverviewFormat
    {
        /// <summary>"+12", "-3" or "0" - always signed except zero.</summary>
        public static string SignedDelta(int delta)
        {
            if (delta > 0)
            {
                return "+" + delta;
            }

            return delta.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>Folds ADJACENT actions that agree in phase, verb, target, formula, reason, quality and stack; order is kept.</summary>
        public static IReadOnlyList<OverviewActionGroup> Group(IReadOnlyList<OverviewAction> actions)
        {
            var groups = new List<OverviewActionGroup>();
            OverviewAction first = null;
            int count = 0;
            int cost = 0;
            foreach (OverviewAction action in actions)
            {
                if (first != null && SameKind(first, action))
                {
                    count++;
                    cost += action.StaminaCost;
                    continue;
                }

                if (first != null)
                {
                    groups.Add(new OverviewActionGroup(first, count, cost));
                }

                first = action;
                count = 1;
                cost = action.StaminaCost;
            }

            if (first != null)
            {
                groups.Add(new OverviewActionGroup(first, count, cost));
            }

            return groups;
        }

        private static bool SameKind(OverviewAction a, OverviewAction b)
        {
            int formulaA = a.Formula != null ? a.Formula.FormulaIndex : -1;
            int formulaB = b.Formula != null ? b.Formula.FormulaIndex : -1;
            return a.Phase == b.Phase && a.VerbKey == b.VerbKey && a.Target == b.Target && formulaA == formulaB
                && a.ReasonKey == b.ReasonKey && a.Quality == b.Quality && a.StackKey == b.StackKey;
        }
    }
}
