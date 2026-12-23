using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Slice 3 AC8 (PracticalRefiner smiths go first), as re-expressed by SPEC-SLICE7 B: routing
    /// is now per action - yield, then refine cost, then roster order - so the PracticalRefiner
    /// advantage is its lower refine cost, and the action records <see cref="RefineRoutingReason"/>.
    /// The full Slice 7 routing matrix lives in <c>RefinePerkRoutingTests</c>.
    /// </summary>
    public class RefineRoutingTests
    {
        private const int Wood = 7;
        private const int Charcoal = 8;

        // Single-input formula (dummy Iron1, 0 second input) so a lone smith with a small
        // amount of wood can produce one observable action without needing charcoal in stock.
        private static RefineFormulaSnapshot WoodToCharcoal(int index = 0)
            => new RefineFormulaSnapshot(
                formulaIndex: index,
                input1: Wood, input1Count: 2,
                input2: 1, input2Count: 0,
                output: Charcoal, outputCount: 3,
                output2: 0, output2Count: 0);

        private static SmithSnapshot Smith(string heroId, int stamina, int refineEnergyCost, bool hasPracticalRefiner, params RefineFormulaSnapshot[] formulas)
            => new SmithSnapshot(
                heroId,
                name: heroId,
                stamina: stamina,
                maxStamina: 100,
                smeltEnergyCost: 10,
                refineEnergyCost: refineEnergyCost,
                refineFormulas: formulas,
                hasCuriousSmelter: false,
                hasPracticalSmelter: false,
                hasPracticalRefiner: hasPracticalRefiner);

        private static MaterialStock Stock(params (int material, int count)[] entries)
        {
            var stock = new MaterialStock();
            foreach (var entry in entries)
            {
                stock.Set(entry.material, entry.count);
            }

            return stock;
        }

        [Fact]
        public void Plan_APracticalRefinerSmithWinsAYieldTie_ByItsLowerRefineCost()
        {
            // hero-plain has no perk and is listed FIRST; hero-perked has PracticalRefiner (and
            // therefore the lower refine cost the perk grants) and is listed SECOND. Both make the
            // same 3 charcoal from 2 wood. Slice 7 routes per action, by yield then cost, so the
            // perked smith must make the charcoal despite being listed second - and say why.
            // (Slice 7: ore in stock gives the charcoal a consumer, D4.)
            var plainSmith = Smith("hero-plain", stamina: 16, refineEnergyCost: 6, hasPracticalRefiner: false, WoodToCharcoal(), OreToIron1());
            var perkedSmith = Smith("hero-perked", stamina: 16, refineEnergyCost: 3, hasPracticalRefiner: true, WoodToCharcoal(), OreToIron1());
            var stock = Stock((Wood, 10), (0, 10)); // 0 = IronOre

            var plan = RefinePlanner.Plan(new[] { plainSmith, perkedSmith }, stock, new MaterialStock());

            // hero-perked (2 refines) makes the charcoal and refines the first ore, each time
            // beating hero-plain on cost; hero-plain (1 refine) then uses the leftover charcoal,
            // with nobody else left to compare against.
            var expected = new[]
            {
                ("hero-perked", 0, RefineRoutingReason.LowerCost),
                ("hero-perked", 1, RefineRoutingReason.LowerCost),
                ("hero-plain", 1, RefineRoutingReason.OnlyCandidate),
            };
            Assert.Equal(expected, plan.Actions.Select(a => (a.HeroId, a.FormulaIndex, a.Reason)).ToArray());
        }

        // IronOre 1 + Charcoal 1 -> Iron1 2.
        private static RefineFormulaSnapshot OreToIron1(int index = 1)
            => new RefineFormulaSnapshot(index, 0, 1, Charcoal, 1, 1, 2, 0, 0);
    }
}
