using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Identical actions of one smith folded into one row ("Refine ... x10"), so a long
    /// plan stays readable. <see cref="Action"/> is the first of them.
    /// </summary>
    public sealed class OverviewActionGroup
    {
        public OverviewAction Action { get; }
        public int Count { get; }

        public OverviewActionGroup(OverviewAction action, int count)
        {
            Action = action;
            Count = count;
        }
    }

    /// <summary>Engine-free number and grouping helpers for the overview rows (unit-tested).</summary>
    public static class OverviewFormat
    {
        /// <summary>
        /// The window's one status line: the run result if there is one, else the most important "why nothing" reason,
        /// else the empty-plan text; "" when there is nothing to say.
        /// </summary>
        public static string StatusLine(string runStatus, string topReason, bool planIsEmpty, string emptyPlanText)
        {
            if (!string.IsNullOrEmpty(runStatus))
            {
                return runStatus;
            }

            if (!string.IsNullOrEmpty(topReason))
            {
                return topReason;
            }

            return planIsEmpty ? emptyPlanText : string.Empty;
        }

        /// <summary>"+12", "-3" or "0" - always signed except zero.</summary>
        public static string SignedDelta(int delta)
        {
            if (delta > 0)
            {
                return "+" + delta;
            }

            return delta.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// Folds identical actions of one smith into one row each, adjacent or not: same phase, verb, target, formula, quality and stack.
        /// The routing reason is not shown, so it does not split rows; only the charcoal preparation stays apart from the same refine.
        /// The rows keep the order of their first occurrence, the count is summed. Actions of different stacks (different
        /// <see cref="OverviewAction.StackKey"/>) are never merged, so every row that carries a stack toggle belongs to exactly one stack.
        /// Display only: the executed plan is untouched.
        /// </summary>
        public static IReadOnlyList<OverviewActionGroup> Group(IReadOnlyList<OverviewAction> actions)
        {
            var firsts = new List<OverviewAction>();
            var counts = new List<int>();
            foreach (OverviewAction action in actions)
            {
                int index = firsts.FindIndex(first => SameKind(first, action));
                if (index < 0)
                {
                    firsts.Add(action);
                    counts.Add(1);
                    continue;
                }

                counts[index]++;
            }

            var groups = new List<OverviewActionGroup>();
            for (int i = 0; i < firsts.Count; i++)
            {
                groups.Add(new OverviewActionGroup(firsts[i], counts[i]));
            }

            return groups;
        }

        private static bool SameKind(OverviewAction a, OverviewAction b)
        {
            int formulaA = a.Formula != null ? a.Formula.FormulaIndex : -1;
            int formulaB = b.Formula != null ? b.Formula.FormulaIndex : -1;
            return a.Phase == b.Phase && a.VerbKey == b.VerbKey && a.Target == b.Target && formulaA == formulaB
                && IsCharcoalPreparation(a) == IsCharcoalPreparation(b) && a.Quality == b.Quality && a.StackKey == b.StackKey;
        }

        private static bool IsCharcoalPreparation(OverviewAction action)
        {
            return action.ReasonKey == OverviewPresentation.CharcoalForSmeltingKey;
        }
    }
}
