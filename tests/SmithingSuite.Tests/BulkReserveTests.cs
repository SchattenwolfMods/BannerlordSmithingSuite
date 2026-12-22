using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>Slice 16: the charcoal reserve rule shared by the bulk smelt and bulk refine steppers.</summary>
    public class BulkReserveTests
    {
        private const int Charcoal = BulkReserve.CharcoalOrdinal;
        private const int IronOre = 0;
        private const int Iron1 = 1;
        private const int Wood = 7;

        private static RefineFormulaSnapshot Formula(int in1, int in1n, int in2, int in2n, int out1, int out1n, int out2 = 1, int out2n = 0)
        {
            return new RefineFormulaSnapshot(0, in1, in1n, in2, in2n, out1, out1n, out2, out2n);
        }

        [Fact]
        public void A_recipe_that_consumes_charcoal_has_a_negative_delta()
        {
            // IronOre 1 + Charcoal 1 -> Iron1 2
            Assert.Equal(-1, BulkReserve.CharcoalDelta(Formula(IronOre, 1, Charcoal, 1, Iron1, 2)));
            // Charcoal as the first input, two of it.
            Assert.Equal(-2, BulkReserve.CharcoalDelta(Formula(Charcoal, 2, IronOre, 1, Iron1, 2)));
        }

        [Fact]
        public void A_recipe_that_makes_charcoal_has_a_positive_delta_and_always_passes()
        {
            RefineFormulaSnapshot woodToCharcoal = Formula(Wood, 2, Iron1, 0, Charcoal, 1);
            Assert.Equal(1, BulkReserve.CharcoalDelta(woodToCharcoal));
            Assert.True(BulkReserve.KeepsReserve(0, BulkReserve.CharcoalDelta(woodToCharcoal), 5));
        }

        [Fact]
        public void Charcoal_in_the_second_output_counts()
        {
            Assert.Equal(3, BulkReserve.CharcoalDelta(Formula(Wood, 2, Iron1, 0, Iron1, 1, Charcoal, 3)));
            // Consumes 1 and returns 1 in Output2: net zero.
            Assert.Equal(0, BulkReserve.CharcoalDelta(Formula(Charcoal, 1, Iron1, 0, Iron1, 1, Charcoal, 1)));
        }

        [Fact]
        public void Dummy_slots_with_count_zero_count_for_nothing()
        {
            // Vanilla's Iron1 x0 second input and an output slot with count 0 on a charcoal ordinal.
            Assert.Equal(0, BulkReserve.CharcoalDelta(Formula(Wood, 2, Charcoal, 0, Iron1, 1, Charcoal, 0)));
            Assert.Equal(0, BulkReserve.CharcoalDelta(null));
        }

        [Fact]
        public void Reserve_zero_always_passes()
        {
            Assert.True(BulkReserve.KeepsReserve(0, -3, 0));
            Assert.True(BulkReserve.KeepsReserve(1, -1, 0));
            Assert.Equal(int.MaxValue, BulkReserve.StepsAllowed(0, -1, 0));
        }

        [Theory]
        [InlineData(6, -1, 5, true)]    // 6 - 1 = 5 == reserve: allowed
        [InlineData(5, -1, 5, false)]   // 5 - 1 = 4 < reserve
        [InlineData(7, -2, 5, true)]    // exactly at the reserve
        [InlineData(6, -2, 5, false)]
        [InlineData(0, 0, 5, true)]     // no charcoal change
        [InlineData(2, 1, 5, true)]     // producing: always
        public void Boundary_stock_plus_delta_equal_to_reserve_is_allowed(int stock, int delta, int reserve, bool expected)
        {
            Assert.Equal(expected, BulkReserve.KeepsReserve(stock, delta, reserve));
        }

        [Theory]
        [InlineData(7, -1, 5, 2)]
        [InlineData(5, -1, 5, 0)]
        [InlineData(3, -1, 5, 0)]
        [InlineData(10, -2, 5, 2)]
        [InlineData(9, -2, 5, 2)]
        public void Steps_allowed_matches_repeating_KeepsReserve(int stock, int delta, int reserve, int expected)
        {
            Assert.Equal(expected, BulkReserve.StepsAllowed(stock, delta, reserve));
            int steps = 0;
            while (BulkReserve.KeepsReserve(stock, delta, reserve) && steps < 100)
            {
                stock += delta;
                steps++;
            }

            Assert.Equal(expected, steps);
        }

        [Fact]
        public void The_smelt_question_counts_only_what_the_reserve_lets_through()
        {
            var eligible = new[] { new BulkSmeltStack(new SmeltCandidate("k", "Maul", 4, false), "Maul", SmeltGuardRules.Default) };
            Assert.Equal(4, BulkSmeltSelection.Planned(eligible, BulkModifier.Ctrl, int.MaxValue));
            Assert.Equal(2, BulkSmeltSelection.Planned(eligible, BulkModifier.Ctrl, 2));
            Assert.Equal(2, BulkSmeltSelection.Planned(eligible, BulkModifier.Shift, 2));
            Assert.Equal(0, BulkSmeltSelection.Planned(eligible, BulkModifier.Shift, 0));
        }

        [Fact]
        public void A_recipe_that_consumes_wood_has_a_negative_wood_delta_and_charcoal_is_unaffected()
        {
            // Wood 2 -> Charcoal 1
            RefineFormulaSnapshot woodToCharcoal = Formula(Wood, 2, Iron1, 0, Charcoal, 1);
            Assert.Equal(-2, BulkReserve.WoodDelta(woodToCharcoal));
            Assert.Equal(0, BulkReserve.WoodDelta(Formula(IronOre, 1, Charcoal, 1, Iron1, 2)));
            Assert.Equal(0, BulkReserve.WoodDelta(null));
        }

        [Fact]
        public void The_wood_delta_obeys_the_same_reserve_rule()
        {
            Assert.True(BulkReserve.KeepsReserve(8, -2, 6));
            Assert.False(BulkReserve.KeepsReserve(7, -2, 6));
            Assert.Equal(1, BulkReserve.StepsAllowed(8, -2, 6));
            Assert.Equal(0, BulkReserve.StepsAllowed(5, -2, 6));
        }
    }
}
