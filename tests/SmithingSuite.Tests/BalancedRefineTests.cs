using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;
using static SmithingSuite.Tests.TestStock;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// SPEC-SLICE15 AC1-AC3: balanced refining (lowest tier below its target first), the charcoal
    /// reserve in both goals and in the smelt planner, and surplus refined upward without drawing a
    /// tier below its target.
    /// </summary>
    public class BalancedRefineTests
    {
        private const int Iron4 = 4;
        private static readonly RefinePolicy Balanced = new RefinePolicy(RefineGoal.Balanced, 10, 5);

        // Wood->Charcoal (yield 3, as with CharcoalMaker), then the whole chain Iron1..Iron6, one formula per step.
        private static SmithSnapshot Smith(int stamina = 100000, string heroId = "hero-1")
            => new SmithSnapshot(
                heroId, name: heroId, stamina: stamina, maxStamina: stamina,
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

        private sealed class Walked
        {
            public RefineAction Action;
            public RefineFormulaSnapshot Formula;
            public MaterialStock Before;
            public MaterialStock After;
        }

        private static List<Walked> Walk(RefinePlan plan, SmithSnapshot smith, MaterialStock start)
            => Walk(plan, new[] { smith }, start);

        private static List<Walked> Walk(RefinePlan plan, SmithSnapshot[] smiths, MaterialStock start)
        {
            var stock = start.Clone();
            var steps = new List<Walked>();
            foreach (var action in plan.Actions)
            {
                var formula = smiths.Single(s => s.HeroId == action.HeroId).RefineFormulas[action.FormulaIndex];
                var before = stock.Clone();
                stock.Apply(formula);
                steps.Add(new Walked { Action = action, Formula = formula, Before = before, After = stock.Clone() });
            }

            return steps;
        }

        private static MaterialStock PlayerStock()
            => Of((IronOre, 138), (Iron1, 145), (4, 2), (Iron5, 38), (Wood, 15));

        private static bool IsIron4To6(RefineFormulaSnapshot formula) => formula.Output >= Iron4 && formula.Output <= Iron6;

        [Fact]
        public void Balanced_RaisesIron2AndIron3_BeforeAnyHigherTierOutput_AndEndsAtTheReserve()
        {
            // AC1 - the player's stock from the proof log.
            var smith = Smith();
            var start = PlayerStock();

            var steps = Walk(RefinePlanner.Plan(new[] { smith }, start, null, Balanced), smith, start);

            // 15 wood make 21 charcoal; 5 stay as the reserve, the other 16 go to the low tiers - the
            // old plan spent all of it on Iron6.
            Assert.DoesNotContain(steps, s => IsIron4To6(s.Formula));
            var last = steps.Last().After;
            Assert.True(last.Get(Iron2) > 0, "Iron2 raised");
            Assert.True(last.Get(Iron3) > 0, "Iron3 raised");
            Assert.True(last.Get(Charcoal) >= 5, "ends with the reserve");

            var highestFirst = Walk(RefinePlanner.Plan(new[] { smith }, start, null, RefinePolicy.HighestTier), smith, start);
            Assert.Contains(highestFirst, s => IsIron4To6(s.Formula));
        }

        [Fact]
        public void Balanced_FirstFillsTheLowestTierBelowTarget_AndSaysSo()
        {
            var smith = Smith();
            var plan = RefinePlanner.Plan(new[] { smith }, PlayerStock(), null, Balanced);

            // Reserve first (charcoal), then Iron2 (Iron1 is already above its target).
            var firstIron = plan.Actions.First(a => a.Why.Kind != RefineWhyKind.Charcoal);
            Assert.Equal(RefineWhyKind.Fill, firstIron.Why.Kind);
            Assert.Equal(Iron2, firstIron.Why.Tier);
            Assert.Equal(0, firstIron.Why.Have);
            Assert.Equal(10, firstIron.Why.Target);
            Assert.Equal(RefineWhyKind.Charcoal, plan.Actions[0].Why.Kind);
            Assert.Equal(5, plan.Actions[0].Why.Target);
        }

        [Fact]
        public void Balanced_RaisesTheInputTierFirst_InsteadOfTakingItBelowItsTarget()
        {
            // D5: Iron2 sits exactly on its target; Iron3 needs 2 of them, so Iron2 is raised first.
            var smith = Smith();
            var start = Of((Iron1, 50), (Iron2, 10), (Charcoal, 20), (IronOre, 0));
            var policy = new RefinePolicy(RefineGoal.Balanced, 10, 0);

            var steps = Walk(RefinePlanner.Plan(new[] { smith }, start, null, policy), smith, start);

            var firstIron3 = steps.First(s => s.Formula.Output == Iron3);
            var consumed = smith.RefineFormulas[3].Input1Count;
            Assert.Equal(Iron2, smith.RefineFormulas[3].Input1);
            Assert.True(firstIron3.Before.Get(Iron2) - consumed >= 10);
            Assert.Equal(Iron3, firstIron3.Action.Why.Tier);
            Assert.All(steps.Where(s => s.Action.Why.Kind == RefineWhyKind.Fill && s.Action.Why.Tier == Iron3),
                s => Assert.True(s.Formula.Output == Iron2 || s.Formula.Output == Iron3));
        }

        [Theory]
        [InlineData(RefineGoal.Balanced)]
        [InlineData(RefineGoal.HighestTier)]
        public void Reserve_IsNeverTakenBelow_ByAnyRefineStep(RefineGoal goal)
        {
            // AC2 - 8 charcoal, 6 wood (3 batches): after the first step charcoal never drops under 5.
            var smith = Smith();
            var start = Of((IronOre, 100), (Iron1, 20), (Wood, 6), (Charcoal, 8));
            var policy = new RefinePolicy(goal, 10, 5);

            var steps = Walk(RefinePlanner.Plan(new[] { smith }, start, null, policy), smith, start);

            Assert.NotEmpty(steps);
            Assert.All(steps, s => Assert.True(s.After.Get(Charcoal) >= 5, "charcoal " + s.After.Get(Charcoal)));
        }

        [Theory]
        [InlineData(RefineGoal.Balanced)]
        [InlineData(RefineGoal.HighestTier)]
        public void AtTheReserveWithoutWood_NothingNeedingCharcoalIsPlanned(RefineGoal goal)
        {
            var smith = Smith();
            var start = Of((IronOre, 100), (Iron1, 100), (Wood, 1), (Charcoal, 5));

            var plan = RefinePlanner.Plan(new[] { smith }, start, null, new RefinePolicy(goal, 10, 5));

            Assert.Empty(plan.Actions);
        }

        [Fact]
        public void Balanced_WithoutWoodOrCharcoal_PlansNothing()
        {
            var plan = RefinePlanner.Plan(new[] { Smith() }, Of((IronOre, 50), (Iron1, 50)), null, Balanced);

            Assert.Empty(plan.Actions);
        }

        [Fact]
        public void Surplus_IsRefinedUpward_AndNoTierEndsBelowItsTarget()
        {
            // AC3 - every tier above target, plenty of charcoal.
            var smith = Smith(stamina: 600);
            var start = Of((IronOre, 50), (Iron1, 40), (Iron2, 15), (Iron3, 15), (Iron4, 15), (Iron5, 15), (Iron6, 15), (Charcoal, 80));
            var policy = new RefinePolicy(RefineGoal.Balanced, 10, 5);

            var steps = Walk(RefinePlanner.Plan(new[] { smith }, start, null, policy), smith, start);

            Assert.NotEmpty(steps);
            Assert.All(steps, s => Assert.Equal(RefineWhyKind.Surplus, s.Action.Why.Kind));
            Assert.All(steps, s =>
            {
                for (var tier = 1; tier <= 6; tier++)
                {
                    Assert.True(s.After.Get(tier) >= 10, "tier " + tier + " fell to " + s.After.Get(tier));
                }
            });
            Assert.True(steps.Last().After.Get(Iron6) > 15, "Iron6 grew from the surplus");
        }

        [Fact]
        public void Surplus_RaisesTheLowestStockedTierFirst_NotTheAlreadyHugeTopTier()
        {
            // T-0699 live case (proof log 2026-12-21 22:03): every tier at or above its target of 10, Iron6 at 230.
            // Surplus must even the tiers out, not feed the top one.
            var smith = Smith(stamina: 600);
            var start = Of((Iron1, 4038), (Iron2, 11), (Iron3, 16), (Iron4, 11), (Iron5, 10), (Iron6, 230), (Wood, 558), (Charcoal, 5));

            var steps = Walk(RefinePlanner.Plan(new[] { smith }, start, null, Balanced), smith, start);

            Assert.NotEmpty(steps);
            Assert.All(steps.Where(s => s.Formula.Output != Charcoal), s => Assert.Equal(RefineWhyKind.Surplus, s.Action.Why.Kind));
            var end = steps.Last().After;
            Assert.Equal(230, end.Get(Iron6));
            Assert.True(end.Get(Iron2) + end.Get(Iron3) + end.Get(Iron4) + end.Get(Iron5) > 11 + 16 + 11 + 10, "the lower tiers grew");
            Assert.All(steps, s =>
            {
                for (var tier = 1; tier <= 6; tier++)
                {
                    Assert.True(s.After.Get(tier) >= 10, "tier " + tier + " fell to " + s.After.Get(tier));
                }
            });
        }

        [Fact]
        public void Surplus_WithEveryTierEqual_StillMakesProgress()
        {
            var smith = Smith(stamina: 600);
            var start = Of((IronOre, 300), (Iron1, 10), (Iron2, 10), (Iron3, 10), (Iron4, 10), (Iron5, 10), (Iron6, 10), (Wood, 200), (Charcoal, 5));

            var steps = Walk(RefinePlanner.Plan(new[] { smith }, start, null, Balanced), smith, start);

            Assert.Contains(steps, s => s.Action.Why.Kind == RefineWhyKind.Surplus);
        }

        // After every step no iron tier is below min(what it was, target) and charcoal is not below min(what it was, reserve).
        private static void AssertFloorsHeld(IEnumerable<Walked> steps, int target, int reserve)
        {
            foreach (var step in steps)
            {
                for (var tier = 1; tier <= 6; tier++)
                {
                    Assert.True(step.After.Get(tier) >= System.Math.Min(step.Before.Get(tier), target),
                        "tier " + tier + " " + step.Before.Get(tier) + " -> " + step.After.Get(tier));
                }

                Assert.True(step.After.Get(Charcoal) >= System.Math.Min(step.Before.Get(Charcoal), reserve),
                    "charcoal " + step.Before.Get(Charcoal) + " -> " + step.After.Get(Charcoal));
            }
        }

        // CharcoalMaker (3 charcoal), IronMaker (Ore -> 3 Iron1); Iron2 -> Iron3 has the Iron1 byproduct.
        private static SmithSnapshot PerkedSmith(string heroId, int stamina)
            => new SmithSnapshot(
                heroId, name: heroId, stamina: stamina, maxStamina: stamina,
                smeltEnergyCost: 10, refineEnergyCost: 4,
                refineFormulas: new[]
                {
                    WoodToCharcoal(0, charcoalOut: 3),
                    OreToIron1(1, iron1Out: 3),
                    Iron1ToIron2(2),
                    Iron2ToIron3(3),
                    new RefineFormulaSnapshot(4, Iron3, 1, Charcoal, 1, Iron4, 1, 0, 0),
                    new RefineFormulaSnapshot(5, Iron4, 1, Charcoal, 1, Iron5, 1, 0, 0),
                    Iron5ToIron6(6),
                },
                hasCuriousSmelter: false, hasPracticalSmelter: false, hasPracticalRefiner: false);

        [Theory]
        [InlineData(RefineGoal.Balanced)]
        [InlineData(RefineGoal.HighestTier)]
        public void MultipleSmithsWithPerkedFormulas_NeverBreakTheFloorsOrTheReserve(RefineGoal goal)
        {
            var smiths = new[] { Smith(stamina: 90, heroId: "plain"), PerkedSmith("perked", 120) };
            var start = Of((IronOre, 60), (Iron1, 12), (Iron2, 9), (Iron3, 10), (Wood, 20), (Charcoal, 2));

            var steps = Walk(RefinePlanner.Plan(smiths, start, null, new RefinePolicy(goal, 10, 5)), smiths, start);

            Assert.NotEmpty(steps);
            Assert.Contains(steps, s => s.Action.HeroId == "perked");
            AssertFloorsHeld(steps, goal == RefineGoal.Balanced ? 10 : 0, 5);
        }

        [Fact]
        public void CallerFloors_AreCombinedWithThePolicy()
        {
            var smith = Smith();
            var start = Of((IronOre, 50), (Iron1, 120), (Wood, 14));
            var floors = Of((Iron1, 100), (Wood, 10));
            var policy = new RefinePolicy(RefineGoal.Balanced, 10, 0);

            var steps = Walk(RefinePlanner.Plan(new[] { smith }, start, floors, policy), smith, start);

            Assert.NotEmpty(steps);
            Assert.All(steps, s => Assert.True(s.After.Get(Iron1) >= 100, "Iron1 " + s.After.Get(Iron1)));
            Assert.All(steps, s => Assert.True(s.After.Get(Wood) >= 10, "Wood " + s.After.Get(Wood)));
            AssertFloorsHeld(steps, 10, 0);
        }

        [Theory]
        [InlineData(RefineGoal.Balanced)]
        [InlineData(RefineGoal.HighestTier)]
        public void Planning_IsBoundedByStamina_AndNoReachedTierFallsBelowItsTarget(RefineGoal goal)
        {
            // Plenty of everything: only the finite stamina ends the loop (the tier chain is a material cycle).
            var smiths = new[] { Smith(stamina: 120, heroId: "a"), PerkedSmith("b", 100) };
            var start = Of((IronOre, 5000), (Iron1, 5000), (Wood, 5000), (Charcoal, 5000));

            var plan = RefinePlanner.Plan(smiths, start, null, new RefinePolicy(goal, 10, 5));

            // Vanilla needs more than 10 stamina per action: 120 at cost 6 = 19, 100 at cost 4 = 23.
            const int capacity = 42;
            Assert.True(plan.Actions.Count <= capacity, "actions " + plan.Actions.Count);
            Assert.True(plan.Actions.Count >= capacity - 2, "stamina is what ends the plan");
            AssertFloorsHeld(Walk(plan, smiths, start), goal == RefineGoal.Balanced ? 10 : 0, 5);
        }

        [Fact]
        public void WithPlentyOfCharcoal_LowerTiersAreFilledBeforeHigherOnesAreMade()
        {
            var smith = Smith();
            var start = Of((IronOre, 300), (Charcoal, 100000));

            var steps = Walk(RefinePlanner.Plan(new[] { smith }, start, null, Balanced), smith, start);

            var firstIron4 = steps.First(s => s.Formula.Output == Iron4);
            Assert.True(firstIron4.Before.Get(Iron1) >= 10 && firstIron4.Before.Get(Iron2) >= 10 && firstIron4.Before.Get(Iron3) >= 10,
                "Iron1-3 at target before the first Iron4");
            var firstIron5 = steps.First(s => s.Formula.Output == Iron5);
            Assert.True(firstIron5.Before.Get(Iron4) >= 10, "Iron4 at target before the first Iron5");
            var firstIron6 = steps.First(s => s.Formula.Output == Iron6);
            Assert.True(firstIron6.Before.Get(Iron5) >= 10, "Iron5 at target before the first Iron6");
        }

        [Fact]
        public void Plan_DoesNotMutateTheCallersStock()
        {
            var start = PlayerStock();

            RefinePlanner.Plan(new[] { Smith() }, start, null, Balanced);

            Assert.Equal(15, start.Get(Wood));
            Assert.Equal(0, start.Get(Charcoal));
        }

        [Fact]
        public void SmeltPlanner_NeverTakesCharcoalBelowTheReserve()
        {
            var smith = Smith();
            var candidate = new SmeltCandidate("sword", "sword", 50, false, 10, "tpl", false, "sword", SmeltCandidate.VanillaCharcoalDelta, false, ItemQualityLevel.Common, false);

            // 7 charcoal, reserve 5: two smelts; at the reserve with no wood: none.
            var two = SmeltPlanner.Plan(new[] { smith }, new[] { candidate }, Of((Charcoal, 7)), null, 5);
            var none = SmeltPlanner.Plan(new[] { smith }, new[] { candidate }, Of((Charcoal, 5), (Wood, 1)), null, 5);
            var legacy = SmeltPlanner.Plan(new[] { smith }, new[] { candidate }, Of((Charcoal, 7)), null);

            Assert.Equal(2, two.Actions.Count);
            Assert.Empty(none.Actions);
            Assert.Empty(none.CharcoalActions);
            Assert.Equal(7, legacy.Actions.Count);
        }

        [Fact]
        public void SmeltPlanner_MakesCharcoalFromWoodOnTopOfTheReserve()
        {
            var smith = Smith(stamina: 30);
            var candidate = new SmeltCandidate("sword", "sword", 1, false, 10, "tpl", false, "sword", SmeltCandidate.VanillaCharcoalDelta, false, ItemQualityLevel.Common, false);

            var plan = SmeltPlanner.Plan(new[] { smith }, new[] { candidate }, Of((Charcoal, 5), (Wood, 4)), null, 5);

            Assert.Single(plan.Actions);
            Assert.Single(plan.CharcoalActions);
            Assert.Equal(RefineWhyKind.Charcoal, plan.CharcoalActions[0].Why.Kind);
        }
    }
}
