using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;
using static SmithingSuite.Tests.TestStock;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// SPEC-SLICE19: the tier curve (target of tier t = round(base x (p/100)^(t-1))) and the Hardwood reserve
    /// (a floor for Wood in both goals, winning over the charcoal reserve).
    /// </summary>
    public class TierCurveTests
    {
        private const int Iron4 = 4;

        private static RefinePolicy Balanced(int target = 10, int charcoalReserve = 5, int curve = 100, int woodReserve = 0)
            => new RefinePolicy(RefineGoal.Balanced, target, charcoalReserve, curve, woodReserve);

        private static RefinePolicy Highest(int charcoalReserve, int woodReserve)
            => new RefinePolicy(RefineGoal.HighestTier, 0, charcoalReserve, 100, woodReserve);

        private static SmithSnapshot Smith(int stamina = 100000)
            => new SmithSnapshot(
                "hero-1", name: "hero-1", stamina: stamina, maxStamina: stamina,
                smeltEnergyCost: 10, refineEnergyCost: 6,
                refineFormulas: new[]
                {
                    WoodToCharcoal(0, charcoalOut: 3),
                    OreToIron1(1),
                    Iron1ToIron2(2),
                    Iron2ToIron3(3),
                    new RefineFormulaSnapshot(4, Iron3, 1, Charcoal, 1, Iron4, 1, 0, 0),
                    new RefineFormulaSnapshot(5, Iron4, 1, Charcoal, 1, Iron5, 1, 0, 0),
                    Iron5ToIron6(6),
                },
                hasCuriousSmelter: false, hasPracticalSmelter: false, hasPracticalRefiner: false);

        private static MaterialStock Walk(RefinePlan plan, SmithSnapshot smith, MaterialStock start, out int lowestWood)
        {
            var stock = start.Clone();
            lowestWood = stock.Get(Wood);
            foreach (var action in plan.Actions)
            {
                stock.Apply(smith.RefineFormulas[action.FormulaIndex]);
                lowestWood = System.Math.Min(lowestWood, stock.Get(Wood));
            }

            return stock;
        }

        [Fact]
        public void TargetFor_with_a_flat_curve_is_the_base_for_every_tier()
        {
            var policy = Balanced(target: 10, curve: 100);
            for (var tier = 1; tier <= 6; tier++)
            {
                Assert.Equal(10, policy.TargetFor(tier));
            }
        }

        [Fact]
        public void TargetFor_at_70_percent_follows_the_spec_example()
        {
            var policy = Balanced(target: 10, curve: 70);
            Assert.Equal(new[] { 10, 7, 5, 3, 2, 2 }, Enumerable.Range(1, 6).Select(policy.TargetFor).ToArray());
        }

        [Fact]
        public void TargetFor_rounds_half_away_from_zero_and_never_goes_below_zero()
        {
            var half = Balanced(target: 5, curve: 50);
            // 5, 2.5, 1.25, 0.625, 0.3125, 0.15625
            Assert.Equal(new[] { 5, 3, 1, 1, 0, 0 }, Enumerable.Range(1, 6).Select(half.TargetFor).ToArray());
            Assert.Equal(0, Balanced(target: 0, curve: 10).TargetFor(6));
        }

        [Fact]
        public void The_curve_is_clamped_to_10_to_100()
        {
            Assert.Equal(100, Balanced(curve: 250).TierCurvePercent);
            Assert.Equal(10, Balanced(curve: 1).TierCurvePercent);
            Assert.Equal(0, Balanced(woodReserve: -3).HardwoodReserve);
        }

        [Fact]
        public void The_three_argument_constructor_means_curve_100_and_no_hardwood_reserve()
        {
            var policy = new RefinePolicy(RefineGoal.Balanced, 10, 5);
            Assert.Equal(100, policy.TierCurvePercent);
            Assert.Equal(0, policy.HardwoodReserve);
        }

        [Fact]
        public void Curve_100_and_no_hardwood_reserve_reproduce_the_old_plan()
        {
            var smith = Smith();
            var start = Of((IronOre, 138), (Iron1, 145), (4, 2), (Iron5, 38), (Wood, 15));

            var old = RefinePlanner.Plan(new[] { smith }, start, null, new RefinePolicy(RefineGoal.Balanced, 10, 5));
            var now = RefinePlanner.Plan(new[] { smith }, start, null, Balanced(10, 5, 100, 0));

            Assert.Equal(
                old.Actions.Select(a => a.FormulaIndex + ":" + a.Why.FoldKey + ":" + a.Why.Target).ToArray(),
                now.Actions.Select(a => a.FormulaIndex + ":" + a.Why.FoldKey + ":" + a.Why.Target).ToArray());
        }

        [Fact]
        public void Fill_actions_carry_the_curve_target_of_their_tier()
        {
            var smith = Smith();
            var start = Of((IronOre, 200), (Wood, 60));

            var plan = RefinePlanner.Plan(new[] { smith }, start, null, Balanced(10, 5, 70, 0));

            var fills = plan.Actions.Where(a => a.Why.Kind == RefineWhyKind.Fill).ToList();
            Assert.Contains(fills, a => a.Why.Tier == 3);
            Assert.All(fills, a => Assert.Equal(Balanced(10, 5, 70, 0).TargetFor(a.Why.Tier), a.Why.Target));
        }

        [Fact]
        public void Balanced_never_makes_charcoal_from_reserved_wood()
        {
            var smith = Smith();
            var start = Of((IronOre, 100), (Wood, 10));

            var plan = RefinePlanner.Plan(new[] { smith }, start, null, Balanced(10, 5, 100, 4));

            int lowestWood;
            Walk(plan, smith, start, out lowestWood);
            Assert.Equal(4, lowestWood);
            Assert.NotEmpty(plan.Actions);
        }

        [Fact]
        public void HighestTier_never_makes_charcoal_from_reserved_wood()
        {
            var smith = Smith();
            var start = Of((IronOre, 100), (Wood, 10));

            var plan = RefinePlanner.Plan(new[] { smith }, start, null, Highest(5, 4));

            int lowestWood;
            Walk(plan, smith, start, out lowestWood);
            Assert.Equal(4, lowestWood);
            Assert.NotEmpty(plan.Actions);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void The_hardwood_reserve_wins_over_the_charcoal_reserve(bool balanced)
        {
            // Charcoal 0, charcoal reserve 5, wood exactly at the wood reserve: nothing may be planned.
            var smith = Smith();
            var start = Of((Wood, 6));
            var policy = balanced ? Balanced(10, 5, 100, 6) : Highest(5, 6);

            Assert.Empty(RefinePlanner.Plan(new[] { smith }, start, null, policy).Actions);
        }

        [Fact]
        public void An_empty_market_plans_nothing_and_does_not_throw()
        {
            var smith = Smith();
            Assert.Empty(RefinePlanner.Plan(new[] { smith }, new MaterialStock(), null, Balanced(10, 5, 70, 8)).Actions);
            Assert.Empty(RefinePlanner.Plan(new[] { smith }, new MaterialStock(), null, Highest(5, 8)).Actions);
            Assert.Empty(RefinePlanner.Plan(new SmithSnapshot[0], new MaterialStock(), null, Balanced(10, 5, 70, 8)).Actions);
        }

        [Fact]
        public void Smelting_does_not_make_charcoal_from_reserved_wood()
        {
            var smith = Smith(stamina: 300);
            var candidate = new SmeltCandidate("sword", "sword", 5, isLocked: false, value: 10, templateId: "tpl",
                templateHasUnopenedParts: false, stackKey: "sword", charcoalDelta: SmeltCandidate.VanillaCharcoalDelta,
                isPlayerCrafted: false, quality: ItemQualityLevel.Common, false);

            var free = SmeltPlanner.Plan(new[] { smith }, new[] { candidate }, Of((Wood, 4)), null, 0, 0);
            var kept = SmeltPlanner.Plan(new[] { smith }, new[] { candidate }, Of((Wood, 4)), null, 0, 4);
            var partly = SmeltPlanner.Plan(new[] { smith }, new[] { candidate }, Of((Wood, 4)), null, 0, 2);

            Assert.NotEmpty(free.Actions);
            Assert.Empty(kept.Actions);
            Assert.Empty(kept.CharcoalActions);
            Assert.Single(partly.CharcoalActions);
        }

        [Fact]
        public void IsSameAs_compares_curve_in_balanced_only_and_the_hardwood_reserve_always()
        {
            Assert.False(Balanced(10, 5, 70, 0).IsSameAs(Balanced(10, 5, 100, 0)));
            Assert.True(Balanced(10, 5, 70, 0).IsSameAs(Balanced(10, 5, 70, 0)));
            Assert.False(Balanced(10, 5, 100, 0).IsSameAs(Balanced(10, 5, 100, 3)));
            Assert.False(Highest(5, 0).IsSameAs(Highest(5, 3)));
            Assert.True(
                new RefinePolicy(RefineGoal.HighestTier, 0, 5, 70, 0).IsSameAs(new RefinePolicy(RefineGoal.HighestTier, 0, 5, 100, 0)));
        }
    }
}
