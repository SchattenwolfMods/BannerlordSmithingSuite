using System.Linq;
using SmithingSuite.Logic;
using Xunit;
using static SmithingSuite.Tests.TestStock;

namespace SmithingSuite.Tests
{
    /// <summary>Slice 20: the ore reserve is a floor for iron ore in both goals; with 0 every plan and proof line is as before.</summary>
    public class OreReserveTests
    {
        private static SmithSnapshot Smith()
            => new SmithSnapshot(
                "hero-1", name: "hero-1", stamina: 100000, maxStamina: 100000,
                smeltEnergyCost: 10, refineEnergyCost: 6,
                refineFormulas: new[]
                {
                    WoodToCharcoal(0, charcoalOut: 3),
                    OreToIron1(1),
                    Iron1ToIron2(2),
                    Iron2ToIron3(3),
                },
                hasCuriousSmelter: false, hasPracticalSmelter: false, hasPracticalRefiner: false);

        private static RefinePolicy Policy(bool balanced, int ore)
            => balanced
                ? new RefinePolicy(RefineGoal.Balanced, 10, 5, 100, 0, ore)
                : new RefinePolicy(RefineGoal.HighestTier, 0, 5, 100, 0, ore);

        private static int OreLeft(RefinePlan plan, SmithSnapshot smith, MaterialStock start)
        {
            var stock = start.Clone();
            var lowest = stock.Get(IronOre);
            foreach (var action in plan.Actions)
            {
                stock.Apply(smith.RefineFormulas[action.FormulaIndex]);
                lowest = System.Math.Min(lowest, stock.Get(IronOre));
            }

            return lowest;
        }

        private static string[] Keys(RefinePlan plan)
            => plan.Actions.Select(a => a.FormulaIndex + ":" + a.Why.FoldKey + ":" + a.Why.Target).ToArray();

        [Theory]
        [InlineData(true, 0)]
        [InlineData(true, 7)]
        [InlineData(true, 30)]
        [InlineData(false, 0)]
        [InlineData(false, 7)]
        [InlineData(false, 30)]
        public void A_refine_plan_never_takes_the_ore_below_the_reserve(bool balanced, int reserve)
        {
            var smith = Smith();
            var start = Of((IronOre, 40), (Charcoal, 50), (Wood, 10));

            var plan = RefinePlanner.Plan(new[] { smith }, start, null, Policy(balanced, reserve));

            Assert.True(OreLeft(plan, smith, start) >= reserve);
            if (reserve > 0)
            {
                Assert.True(OreLeft(plan, smith, start) < 40 || reserve >= 40, "the plan should still use the ore above the reserve");
                Assert.NotEmpty(plan.Actions);
            }
        }

        [Fact]
        public void A_reserve_at_or_above_the_stock_plans_no_ore_refine()
        {
            var smith = Smith();
            var start = Of((IronOre, 10), (Charcoal, 50));

            Assert.DoesNotContain(RefinePlanner.Plan(new[] { smith }, start, null, Policy(true, 10)).Actions, a => a.FormulaIndex == 1);
            Assert.DoesNotContain(RefinePlanner.Plan(new[] { smith }, start, null, Policy(false, 25)).Actions, a => a.FormulaIndex == 1);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Ore_reserve_0_gives_the_plan_of_the_policy_without_it(bool balanced)
        {
            var smith = Smith();
            foreach (var start in new[]
            {
                Of((IronOre, 40), (Charcoal, 50), (Wood, 10)),
                Of((IronOre, 3), (Iron1, 12), (Charcoal, 4)),
                Of((IronOre, 0), (Wood, 9)),
            })
            {
                var omitted = balanced
                    ? new RefinePolicy(RefineGoal.Balanced, 10, 5, 100, 0)
                    : new RefinePolicy(RefineGoal.HighestTier, 0, 5, 100, 0);
                var before = Keys(RefinePlanner.Plan(new[] { smith }, start, null, omitted));
                var now = Keys(RefinePlanner.Plan(new[] { smith }, start, null, Policy(balanced, 0)));
                Assert.Equal(before, now);
            }
        }

        [Fact]
        public void The_ore_reserve_is_clamped_and_defaults_to_0()
        {
            Assert.Equal(0, Policy(true, -4).OreReserve);
            Assert.Equal(0, new RefinePolicy(RefineGoal.Balanced, 10, 5).OreReserve);
            Assert.Equal(0, RefinePolicy.HighestTier.OreReserve);
            Assert.Equal(6, Policy(false, 6).OreReserve);
        }

        [Fact]
        public void IsSameAs_distinguishes_the_ore_reserve()
        {
            Assert.False(Policy(true, 0).IsSameAs(Policy(true, 3)));
            Assert.False(Policy(false, 0).IsSameAs(Policy(false, 3)));
            Assert.True(Policy(false, 3).IsSameAs(Policy(false, 3)));
        }

        [Fact]
        public void The_reserve_alone_makes_floors_and_none_means_no_floors()
        {
            Assert.Null(new RefinePolicy(RefineGoal.HighestTier, 0, 0).ReserveFloors());
            Assert.Equal(4, new RefinePolicy(RefineGoal.HighestTier, 0, 0, 100, 0, 4).ReserveFloors().Get(IronOre));
        }

        [Fact]
        public void RunStart_has_no_orereserve_field_at_0_and_names_it_above_0()
        {
            var smiths = new[] { Smith() };
            string zero = ProofFormat.RunStart("t", "menu-auto", "Town", 50, smiths, 0, new RefinePolicy(RefineGoal.Balanced, 10, 5, 70, 8, 0));
            string set = ProofFormat.RunStart("t", "menu-auto", "Town", 50, smiths, 0, new RefinePolicy(RefineGoal.Balanced, 10, 5, 70, 8, 4));

            Assert.EndsWith("curve=70 woodres=8 targets=10/7/5/3/2/2", zero);
            Assert.DoesNotContain("orereserve", zero);
            Assert.EndsWith("curve=70 woodres=8 orereserve=4 targets=10/7/5/3/2/2", set);
        }

        [Fact]
        public void The_ore_delta_is_negative_for_ore_recipes_and_obeys_the_reserve_rule()
        {
            Assert.Equal(-1, BulkReserve.OreDelta(OreToIron1()));
            Assert.Equal(0, BulkReserve.OreDelta(WoodToCharcoal()));
            Assert.Equal(0, BulkReserve.OreDelta(null));
            Assert.True(BulkReserve.KeepsReserve(5, BulkReserve.OreDelta(OreToIron1()), 4));
            Assert.False(BulkReserve.KeepsReserve(4, BulkReserve.OreDelta(OreToIron1()), 4));
            Assert.True(BulkReserve.KeepsReserve(0, BulkReserve.OreDelta(OreToIron1()), 0));
            Assert.Equal(2, BulkReserve.StepsAllowed(6, BulkReserve.OreDelta(OreToIron1()), 4));
        }
    }
}
