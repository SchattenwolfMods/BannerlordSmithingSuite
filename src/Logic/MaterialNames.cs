namespace SmithingSuite.Logic
{
    /// <summary>
    /// Readable names for the nine vanilla CraftingMaterials slots (IronOre=0 .. Charcoal=8) and for a
    /// refine formula. Engine-free, shared by the verbose trace and the proof log.
    /// </summary>
    public static class MaterialNames
    {
        public const int Count = 9;

        public static string Name(int ordinal)
        {
            switch (ordinal)
            {
                case 0: return "IronOre";
                case 1: return "Iron1";
                case 2: return "Iron2";
                case 3: return "Iron3";
                case 4: return "Iron4";
                case 5: return "Iron5";
                case 6: return "Iron6";
                case 7: return "Wood";
                case 8: return "Charcoal";
                default: return "?";
            }
        }

        /// <summary>
        /// Renders a formula like "Wood 2 -&gt; Charcoal 3", never printing vanilla's dummy second-input/second-output slots.
        /// </summary>
        public static string Describe(RefineFormulaSnapshot formula)
        {
            if (formula == null)
            {
                return "?";
            }

            string inputs = Name(formula.Input1) + " " + formula.Input1Count;
            if (formula.HasSecondInput)
            {
                inputs += " + " + Name(formula.Input2) + " " + formula.Input2Count;
            }

            string outputs = Name(formula.Output) + " " + formula.OutputCount;
            if (formula.Output2Count > 0)
            {
                outputs += " + " + Name(formula.Output2) + " " + formula.Output2Count;
            }

            return inputs + " -> " + outputs;
        }
    }
}
