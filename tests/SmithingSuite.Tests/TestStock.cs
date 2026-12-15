using SmithingSuite.Logic;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Shared material-stock fixtures. Smelting consumes charcoal since Slice 7, so tests that pin
    /// routing/capacity behaviour (not the charcoal rule) plan against a stock whose charcoal can
    /// never be the binding constraint - that keeps them testing exactly what they tested before.
    /// </summary>
    internal static class TestStock
    {
        public const int IronOre = 0;
        public const int Iron1 = 1;
        public const int Iron2 = 2;
        public const int Iron3 = 3;
        public const int Iron5 = 5;
        public const int Iron6 = 6;
        public const int Wood = 7;
        public const int Charcoal = 8;

        public static MaterialStock AmpleCharcoal()
        {
            return Of((Charcoal, 100000));
        }

        public static MaterialStock Of(params (int material, int count)[] entries)
        {
            var stock = new MaterialStock();
            foreach (var entry in entries)
            {
                stock.Set(entry.material, entry.count);
            }

            return stock;
        }

        /// <summary>Vanilla [0]: Wood 2 -&gt; Charcoal (CharcoalMaker ? 3 : 1).</summary>
        public static RefineFormulaSnapshot WoodToCharcoal(int index = 0, int charcoalOut = 1)
            => new RefineFormulaSnapshot(index, Wood, 2, Iron1, 0, Charcoal, charcoalOut, 0, 0);

        /// <summary>Vanilla [1]: IronOre 1 + Charcoal 1 -&gt; Iron1 (IronMaker ? 3 : 2).</summary>
        public static RefineFormulaSnapshot OreToIron1(int index = 1, int iron1Out = 2)
            => new RefineFormulaSnapshot(index, IronOre, 1, Charcoal, 1, Iron1, iron1Out, 0, 0);

        /// <summary>Vanilla [2]: Iron1 1 + Charcoal 1 -&gt; Iron2 1.</summary>
        public static RefineFormulaSnapshot Iron1ToIron2(int index = 2)
            => new RefineFormulaSnapshot(index, Iron1, 1, Charcoal, 1, Iron2, 1, 0, 0);

        /// <summary>Vanilla [3]: Iron2 2 + Charcoal 1 -&gt; Iron3 1 + Iron1 1.</summary>
        public static RefineFormulaSnapshot Iron2ToIron3(int index = 3)
            => new RefineFormulaSnapshot(index, Iron2, 2, Charcoal, 1, Iron3, 1, Iron1, 1);

        /// <summary>Vanilla SteelMaker3: Iron5 2 + Charcoal 1 -&gt; Iron6 1 + Iron1 1.</summary>
        public static RefineFormulaSnapshot Iron5ToIron6(int index)
            => new RefineFormulaSnapshot(index, Iron5, 2, Charcoal, 1, Iron6, 1, Iron1, 1);
    }
}
