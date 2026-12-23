using System.Linq;
using SmithingSuite.Logic;
using Xunit;
using static SmithingSuite.Tests.TestStock;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// SPEC-SLICE7 B (AC5, AC6): the refine planner is action-major - each step picks what to
    /// refine, then the smith that does it best (yield, then cost, then roster order) - and it no
    /// longer makes charcoal that nothing in the phase will consume.
    /// </summary>
    public class RefinePerkRoutingTests
    {
        private static SmithSnapshot Smith(string heroId, int stamina, int refineEnergyCost, params RefineFormulaSnapshot[] formulas)
            => new SmithSnapshot(heroId, heroId, stamina, maxStamina: 300, smeltEnergyCost: 10,
                refineEnergyCost: refineEnergyCost, refineFormulas: formulas);

        [Fact]
        public void Plan_CharcoalMakerMakesTheCharcoal_AndIronMakerRefinesTheOre()
        {
            // AC5 - roster order is deliberately the worst one: the plain smith first.
            var plain = Smith("hero-plain", 70, 6, WoodToCharcoal(0, charcoalOut: 1), OreToIron1(1, iron1Out: 2));
            var ironMaker = Smith("hero-ironmaker", 70, 6, WoodToCharcoal(0, charcoalOut: 1), OreToIron1(1, iron1Out: 3));
            var charcoalMaker = Smith("hero-charcoalmaker", 70, 6, WoodToCharcoal(0, charcoalOut: 3), OreToIron1(1, iron1Out: 2));
            var stock = Of((Wood, 100), (IronOre, 100));

            var plan = RefinePlanner.Plan(new[] { plain, ironMaker, charcoalMaker }, stock, null);

            // Each smith: 60 / 6 = 10 refines. Iron is picked first: the IronMaker (3 Iron1 per
            // ore) wins on yield; charcoal is made just in time by the CharcoalMaker (3 per wood).
            // So: 1 charcoal batch per 3 ore refines. After the IronMaker is spent, plain and the
            // CharcoalMaker tie on ore (yield 2, cost 6) - roster order picks plain. In the end the
            // CharcoalMaker is the only smith with stamina: no competitor, reason OnlyCandidate.
            var cm = "hero-charcoalmaker";
            var im = "hero-ironmaker";
            var pl = "hero-plain";
            var hy = RefineRoutingReason.HigherYield;
            var ro = RefineRoutingReason.RosterOrder;
            var only = RefineRoutingReason.OnlyCandidate;
            var expected = new[]
            {
                (cm, 0, hy), (im, 1, hy), (im, 1, hy), (im, 1, hy),
                (cm, 0, hy), (im, 1, hy), (im, 1, hy), (im, 1, hy),
                (cm, 0, hy), (im, 1, hy), (im, 1, hy), (im, 1, hy),
                (cm, 0, hy), (im, 1, hy),
                (pl, 1, ro), (pl, 1, ro),
                (cm, 0, hy), (pl, 1, ro), (pl, 1, ro), (pl, 1, ro),
                (cm, 0, hy), (pl, 1, ro), (pl, 1, ro), (pl, 1, ro),
                (cm, 0, hy), (pl, 1, ro), (pl, 1, ro),
                (cm, 1, only), (cm, 0, only), (cm, 1, only),
            };
            var actual = plan.Actions.Select(a => (a.HeroId, a.FormulaIndex, a.Reason)).ToArray();
            Assert.Equal(expected, actual);
        }

        [Fact]
        public void Plan_PracticalRefinerWinsAYieldTie_WithReasonLowerCost()
        {
            var plain = Smith("hero-plain", 70, 6, OreToIron1(0));
            var practical = Smith("hero-practical", 70, 4, OreToIron1(0));
            var stock = Of((IronOre, 1), (Charcoal, 10));

            var plan = RefinePlanner.Plan(new[] { plain, practical }, stock, null);

            var action = Assert.Single(plan.Actions);
            Assert.Equal("hero-practical", action.HeroId);
            Assert.Equal(RefineRoutingReason.LowerCost, action.Reason);
        }

        [Fact]
        public void Plan_FullTie_GoesToRosterOrder_WithReasonRosterOrder()
        {
            var first = Smith("hero-first", 70, 6, OreToIron1(0));
            var second = Smith("hero-second", 70, 6, OreToIron1(0));

            var plan = RefinePlanner.Plan(new[] { first, second }, Of((IronOre, 1), (Charcoal, 10)), null);

            var action = Assert.Single(plan.Actions);
            Assert.Equal("hero-first", action.HeroId);
            Assert.Equal(RefineRoutingReason.RosterOrder, action.Reason);
        }

        [Fact]
        public void Plan_HigherTierBeatsYieldAndCost()
        {
            // Tier is decided before routing: the Iron2 refine wins over a cheaper, higher-yield
            // ore refine by another smith.
            var steelSmith = Smith("hero-steel", 16, 6, Iron1ToIron2(0));
            var oreSmith = Smith("hero-ore", 16, 3, OreToIron1(0, iron1Out: 3));

            var plan = RefinePlanner.Plan(new[] { oreSmith, steelSmith }, Of((IronOre, 5), (Iron1, 5), (Charcoal, 10)), null);

            Assert.Equal("hero-steel", plan.Actions[0].HeroId);
            // hero-steel is the only smith with a tier-2 formula: nothing equivalent to compare.
            Assert.Equal(RefineRoutingReason.OnlyCandidate, plan.Actions[0].Reason);
        }

        [Fact]
        public void Plan_MakesNoCharcoal_WhenNoIronFormulaHasItsOtherInputs()
        {
            // AC6 - wood and stamina are plentiful, but there is no ore (or any iron) to consume
            // the charcoal: D4 says that stamina belongs to the rest smelt pass.
            var smith = Smith("hero-1", 100, 6, WoodToCharcoal(0, charcoalOut: 3), OreToIron1(1), Iron1ToIron2(2));

            var plan = RefinePlanner.Plan(new[] { smith }, Of((Wood, 100)), null);

            Assert.Empty(plan.Actions);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void Plan_WithOneOre_MakesAtMostOneCharcoalBatch_SurplusBelowYield(int charcoalYield)
        {
            // (a) Just in time: plenty of wood and 10 refines of stamina, but only one ore to
            // consume charcoal. Exactly one charcoal refine, then the ore refine; the leftover
            // charcoal is at most yield - 1, and the remaining stamina is left for the rest pass.
            var smith = Smith("hero-1", 60, 6, WoodToCharcoal(0, charcoalOut: charcoalYield), OreToIron1(1));
            var stock = Of((Wood, 100), (IronOre, 1));

            var plan = RefinePlanner.Plan(new[] { smith }, stock, null);

            Assert.Equal(new[] { 0, 1 }, plan.Actions.Select(a => a.FormulaIndex).ToArray());
            var charcoalLeft = plan.Actions.Count(a => a.FormulaIndex == 0) * charcoalYield
                - plan.Actions.Count(a => a.FormulaIndex == 1);
            Assert.True(charcoalLeft <= charcoalYield - 1);
        }

        [Fact]
        public void Plan_YieldOneAndYieldThreeProducers_InterleaveJustInTime()
        {
            // (b) Plenty of ore and wood; 24 / 6 = 4 refines each. hero-one (charcoal yield 1) is
            // listed first and wins the ore ties by roster order; hero-three (yield 3) makes every
            // charcoal batch by yield, only when the next ore refine lacks charcoal. Once hero-one
            // is spent, hero-three uses the leftover charcoal itself (no competitor: OnlyCandidate).
            var one = Smith("hero-one", 34, 6, WoodToCharcoal(0, charcoalOut: 1), OreToIron1(1));
            var three = Smith("hero-three", 34, 6, WoodToCharcoal(0, charcoalOut: 3), OreToIron1(1));

            var plan = RefinePlanner.Plan(new[] { one, three }, Of((Wood, 100), (IronOre, 100)), null);

            var hy = RefineRoutingReason.HigherYield;
            var ro = RefineRoutingReason.RosterOrder;
            var only = RefineRoutingReason.OnlyCandidate;
            var expected = new[]
            {
                ("hero-three", 0, hy), ("hero-one", 1, ro), ("hero-one", 1, ro), ("hero-one", 1, ro),
                ("hero-three", 0, hy), ("hero-one", 1, ro),
                ("hero-three", 1, only), ("hero-three", 1, only),
            };
            Assert.Equal(expected, plan.Actions.Select(a => (a.HeroId, a.FormulaIndex, a.Reason)).ToArray());

            // 6 charcoal made, 6 consumed - nothing stockpiled.
            Assert.Equal(6, plan.Actions.Count(a => a.FormulaIndex == 1));
        }

        [Fact]
        public void Plan_DoesNotMakeCharcoal_WhenNobodyCouldPayTheIronActionAfterwards()
        {
            // One refine of stamina, ore but no charcoal: making charcoal would spend it.
            var smith = Smith("hero-1", 6, 6, WoodToCharcoal(0, charcoalOut: 3), OreToIron1(1));

            var plan = RefinePlanner.Plan(new[] { smith }, Of((Wood, 100), (IronOre, 10)), null);

            Assert.Empty(plan.Actions);
        }

        [Fact]
        public void Plan_ProducerMayDifferFromTheIronSmith_WhenTheIronSmithCanStillPay()
        {
            // hero-iron has no charcoal formula; hero-coal has one refine of stamina. Charcoal by
            // hero-coal is fine because hero-iron can still pay the ore refine afterwards.
            var coal = Smith("hero-coal", 16, 6, WoodToCharcoal(0, charcoalOut: 3));
            var iron = Smith("hero-iron", 16, 6, OreToIron1(0));

            var plan = RefinePlanner.Plan(new[] { coal, iron }, Of((Wood, 100), (IronOre, 10)), null);

            Assert.Equal(new[] { ("hero-coal", 0), ("hero-iron", 0) }, plan.Actions.Select(a => (a.HeroId, a.FormulaIndex)).ToArray());
        }

        [Fact]
        public void Plan_BestProducerWouldStarveTheTopTierAction_NextProducerMakesTheCharcoal()
        {
            // hero-steel (CharcoalMaker, SteelMaker3) is the best charcoal producer AND the only
            // smith with the tier-6 formula, with stamina for one refine. Its own charcoal refine
            // would leave nobody to run tier 6, so hero-plain must make the charcoal instead.
            var steel = Smith("hero-steel", 16, 6, WoodToCharcoal(0, charcoalOut: 3), Iron5ToIron6(1));
            var plain = Smith("hero-plain", 70, 6, WoodToCharcoal(0), OreToIron1(1));

            var plan = RefinePlanner.Plan(new[] { steel, plain }, Of((Iron5, 2), (Wood, 10)), null);

            // hero-steel's own producer option failed the check, so nothing viable was compared.
            var only = RefineRoutingReason.OnlyCandidate;
            Assert.Equal(
                new[] { ("hero-plain", 0, only), ("hero-steel", 1, only) },
                plan.Actions.Select(a => (a.HeroId, a.FormulaIndex, a.Reason)).ToArray());
        }

        [Fact]
        public void Plan_NoProducerWorksForTheTopTier_FallsBackToTheNextLowerTier()
        {
            // hero-steel is the only charcoal producer and the only tier-6 smith, with stamina for
            // one refine: no charcoal can ever reach the tier-6 action. Spec B step 3 stops only
            // when NO iron action can get its charcoal - the tier-1 ore refine by hero-ore can.
            var steel = Smith("hero-steel", 16, 6, WoodToCharcoal(0), Iron5ToIron6(1));
            var ore = Smith("hero-ore", 70, 6, OreToIron1(0));

            var plan = RefinePlanner.Plan(new[] { steel, ore }, Of((Iron5, 2), (IronOre, 5), (Wood, 2)), null);

            var only = RefineRoutingReason.OnlyCandidate;
            Assert.Equal(
                new[] { ("hero-steel", 0, only), ("hero-ore", 0, only) },
                plan.Actions.Select(a => (a.HeroId, a.FormulaIndex, a.Reason)).ToArray());
        }

        [Fact]
        public void Plan_NeverExceedsAnySmithsRefineCapacity()
        {
            var a = Smith("hero-a", 25, 6, WoodToCharcoal(0, charcoalOut: 3), OreToIron1(1, iron1Out: 3), Iron1ToIron2(2), Iron2ToIron3(3));
            var b = Smith("hero-b", 40, 4, WoodToCharcoal(0), OreToIron1(1), Iron1ToIron2(2), Iron2ToIron3(3));
            var smiths = new[] { a, b };

            var plan = RefinePlanner.Plan(smiths, Of((Wood, 1000), (IronOre, 1000)), null);

            foreach (var smith in smiths)
            {
                Assert.True(plan.Actions.Count(x => x.HeroId == smith.HeroId) <= smith.RefineCapacity);
            }
        }
    }
}
