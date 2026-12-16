using System;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// The charcoal reserve rule of a bulk step (Slice 16 D2 with the Slice 15 setting), engine-free so the smelt and the
    /// refine stepper share one implementation.
    /// </summary>
    public static class BulkReserve
    {
        /// <summary>Ordinal of <c>CraftingMaterials.Charcoal</c> (see <see cref="RefineFormulaSnapshot"/>).</summary>
        public const int CharcoalOrdinal = 8;

        /// <summary>
        /// Net charcoal change of one application of the recipe: charcoal in the outputs minus charcoal in the inputs.
        /// A zero count is a dummy slot (vanilla's Iron1 x0) and counts as nothing.
        /// </summary>
        public static int CharcoalDelta(RefineFormulaSnapshot formula)
        {
            if (formula == null)
            {
                return 0;
            }

            return Slot(formula.Output, formula.OutputCount) + Slot(formula.Output2, formula.Output2Count)
                - Slot(formula.Input1, formula.Input1Count) - Slot(formula.Input2, formula.Input2Count);
        }

        private static int Slot(int material, int count)
        {
            return material == CharcoalOrdinal && count > 0 ? count : 0;
        }

        /// <summary>
        /// True when a step that changes the charcoal by <paramref name="delta"/> may run: it does not take the stock below
        /// <paramref name="reserve"/>. Steps that keep or raise the charcoal (delta >= 0) and a reserve of 0 always pass
        /// (a reserve of 0 is vanilla: the materials check alone decides).
        /// </summary>
        public static bool KeepsReserve(int stock, int delta, int reserve)
        {
            return reserve <= 0 || delta >= 0 || stock + delta >= reserve;
        }

        /// <summary>How many consecutive steps of <paramref name="delta"/> the reserve allows from <paramref name="stock"/> (int.MaxValue = unlimited).</summary>
        public static int StepsAllowed(int stock, int delta, int reserve)
        {
            if (reserve <= 0 || delta >= 0)
            {
                return int.MaxValue;
            }

            return stock < reserve ? 0 : (stock - reserve) / -delta;
        }
    }
}
