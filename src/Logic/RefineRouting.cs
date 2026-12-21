using System;
using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// The routing rule both planners share for "which smith applies this refine step"
    /// (SPEC-SLICE7 A and B): higher yield, then lower refine cost, then roster order, then
    /// formula index - and the <see cref="RefineRoutingReason"/> that states which of those keys
    /// decided. One implementation, so the charcoal refines planned inside a smelt phase and the
    /// ones planned by <see cref="RefinePlanner"/> can never route by different rules.
    /// </summary>
    internal static class RefineRouting
    {
        /// <summary>Ordinal of <c>CraftingMaterials.Charcoal</c> - see RefineFormulaSnapshot.</summary>
        public const int Charcoal = 8;

        /// <summary>Ordinal of <c>CraftingMaterials.IronOre</c> - see RefineFormulaSnapshot.</summary>
        public const int IronOre = 0;

        /// <summary>Ordinal of <c>CraftingMaterials.Wood</c> (Hardwood) - see RefineFormulaSnapshot.</summary>
        public const int Wood = 7;

        /// <summary>One smith that could apply one formula right now.</summary>
        public struct Option
        {
            public int SmithIndex;
            public SmithSnapshot Smith;
            public RefineFormulaSnapshot Formula;

            /// <summary>Amount of the material this step is for (charcoal, or the primary iron output).</summary>
            public int Yield;
        }

        public static bool ProducesCharcoal(RefineFormulaSnapshot formula)
        {
            return CharcoalYield(formula) > 0;
        }

        /// <summary>Charcoal one application of <paramref name="formula"/> produces (CharcoalMaker: 3 instead of 1).</summary>
        public static int CharcoalYield(RefineFormulaSnapshot formula)
        {
            var yield = 0;
            if (formula.Output == Charcoal)
            {
                yield += formula.OutputCount;
            }

            if (formula.Output2 == Charcoal)
            {
                yield += formula.Output2Count;
            }

            return yield;
        }

        /// <summary>
        /// True when this smith's free stamina still covers one refine. A non-positive cost means
        /// "cannot refine" (same guard as <see cref="SmithSnapshot.RefineCapacity"/>) - and it is
        /// also what bounds every planning loop: each planned refine spends a positive amount of
        /// finite stamina.
        /// </summary>
        public static bool CanPayRefine(SmithSnapshot smith, int freeStamina)
        {
            return smith.RefineEnergyCost > 0 && freeStamina >= smith.RefineEnergyCost;
        }

        /// <summary>
        /// Every (smith, charcoal formula) pair that could run right now against
        /// <paramref name="stock"/>, in roster order.
        /// </summary>
        public static List<Option> CharcoalOptions(
            IReadOnlyList<SmithSnapshot> smiths, int[] freeStamina, MaterialStock stock, MaterialStock floors)
        {
            var options = new List<Option>();
            for (var i = 0; i < smiths.Count; i++)
            {
                if (!CanPayRefine(smiths[i], freeStamina[i]))
                {
                    continue;
                }

                foreach (var formula in smiths[i].RefineFormulas)
                {
                    if (formula != null && ProducesCharcoal(formula) && stock.CanApply(formula, floors))
                    {
                        options.Add(new Option { SmithIndex = i, Smith = smiths[i], Formula = formula, Yield = CharcoalYield(formula) });
                    }
                }
            }

            return options;
        }

        /// <summary>
        /// Picks the best option (yield desc, refine cost asc, roster index asc, formula index asc)
        /// and states why it beat the runner-up - the best option of a DIFFERENT smith; see
        /// <see cref="RefineRoutingReason"/>. Returns false for an empty list.
        /// </summary>
        public static bool TryChoose(List<Option> options, out Option chosen, out RefineRoutingReason reason)
        {
            return TryChoose(options, option => true, out chosen, out reason);
        }

        /// <summary>
        /// Like <see cref="TryChoose(List{Option}, out Option, out RefineRoutingReason)"/>, but only
        /// options that pass <paramref name="isViable"/> count - for both the choice and the
        /// runner-up. Walks the options in ranking order and takes the first viable one, so a
        /// better-ranked option that fails the check (e.g. the best charcoal producer would spend
        /// the stamina the consumer needs) never blocks a worse-ranked one that passes. Returns
        /// false when no option is viable.
        /// </summary>
        public static bool TryChoose(List<Option> options, Func<Option, bool> isViable, out Option chosen, out RefineRoutingReason reason)
        {
            chosen = default(Option);
            reason = RefineRoutingReason.OnlyCandidate;

            var ranked = new List<Option>(options);
            ranked.Sort(Compare);

            var chosenAt = -1;
            for (var i = 0; i < ranked.Count; i++)
            {
                if (isViable(ranked[i]))
                {
                    chosen = ranked[i];
                    chosenAt = i;
                    break;
                }
            }

            if (chosenAt < 0)
            {
                return false;
            }

            // Everything ranked before the choice failed the check, so the runner-up is the first
            // viable option of another smith after it.
            for (var i = chosenAt + 1; i < ranked.Count; i++)
            {
                if (ranked[i].SmithIndex != chosen.SmithIndex && isViable(ranked[i]))
                {
                    reason = ReasonAgainst(chosen, ranked[i]);
                    break;
                }
            }

            return true;
        }

        private static RefineRoutingReason ReasonAgainst(Option chosen, Option runnerUp)
        {
            if (chosen.Yield > runnerUp.Yield)
            {
                return RefineRoutingReason.HigherYield;
            }

            if (chosen.Smith.RefineEnergyCost < runnerUp.Smith.RefineEnergyCost)
            {
                return RefineRoutingReason.LowerCost;
            }

            return RefineRoutingReason.RosterOrder;
        }

        // Negative when a ranks before b.
        private static int Compare(Option a, Option b)
        {
            if (a.Yield != b.Yield)
            {
                return a.Yield > b.Yield ? -1 : 1;
            }

            if (a.Smith.RefineEnergyCost != b.Smith.RefineEnergyCost)
            {
                return a.Smith.RefineEnergyCost < b.Smith.RefineEnergyCost ? -1 : 1;
            }

            if (a.SmithIndex != b.SmithIndex)
            {
                return a.SmithIndex < b.SmithIndex ? -1 : 1;
            }

            return a.Formula.FormulaIndex.CompareTo(b.Formula.FormulaIndex);
        }
    }
}
