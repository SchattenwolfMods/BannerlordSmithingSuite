using System;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;
using static SmithingSuite.Tests.TestStock;

namespace SmithingSuite.Tests
{
    /// <summary>SPEC-SLICE17 AC1: what a design is missing, and the refine steps that cover exactly that.</summary>
    public class DesignRefinePlannerTests
    {
        private static SmithSnapshot Smith(int stamina = 600, int cost = 6, string id = "hero-1")
            => new SmithSnapshot(id, id, stamina, stamina, 10, cost,
                new[] { WoodToCharcoal(0, 1), OreToIron1(1, 2), Iron1ToIron2(2), Iron2ToIron3(3) },
                false, false, false);

        private static MaterialStock Playing()
            => Of((Iron1, 143), (Iron2, 2), (Wood, 1), (Charcoal, 5));

        private static MaterialStock Cost(params (int material, int count)[] entries) => Of(entries);

        private static MaterialStock Walk(DesignRefinePlan plan, SmithSnapshot smith, MaterialStock start)
        {
            var stock = start.Clone();
            foreach (var action in plan.Actions)
            {
                var formula = smith.RefineFormulas[action.FormulaIndex];
                Assert.True(stock.CanApply(formula, null), "step must be payable when it runs");
                stock.Apply(formula);
            }

            return stock;
        }

        [Fact]
        public void ShortfallIsTheNeedBeyondTheStock()
        {
            var missing = DesignRefinePlanner.Shortfall(Cost((Iron2, 4), (Charcoal, 1), (Wood, 1)), Playing());

            Assert.Equal(2, missing.Get(Iron2));
            Assert.Equal(0, missing.Get(Charcoal));
            Assert.Equal(0, missing.Get(Wood));
        }

        [Fact]
        public void NothingMissingPlansNothing()
        {
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Playing(), Cost((Iron2, 2), (Charcoal, 1)), 5);

            Assert.True(plan.IsComplete);
            Assert.False(plan.HasMissing);
            Assert.Empty(plan.Actions);
            Assert.Equal(0, plan.ReserveUsed);
        }

        [Fact]
        public void PlayersCase_TwoWroughtCoveredAndReserveUseReported()
        {
            var smith = Smith();
            var cost = Cost((Iron2, 4), (Charcoal, 1));
            var plan = DesignRefinePlanner.Plan(new[] { smith }, Playing(), cost, 5);

            Assert.True(plan.IsComplete);
            Assert.Equal(2, plan.Actions.Count);
            Assert.All(plan.Actions, a => Assert.Equal(2, a.FormulaIndex));
            Assert.Equal(2, plan.ReserveUsed);
            Assert.Equal(5, plan.Reserve);
            var after = Walk(plan, smith, Playing());
            Assert.Equal(4, after.Get(Iron2));
            Assert.Equal(3, after.Get(Charcoal));
        }

        [Fact]
        public void NeverMoreThanNeeded_OneMissingIsOneStep()
        {
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Playing(), Cost((Iron2, 3)), 0);

            Assert.True(plan.IsComplete);
            Assert.Single(plan.Actions);
        }

        [Fact]
        public void CharcoalIsMadeFromHardwoodWhenTheDesignNeedsItAndStockIsShort()
        {
            var smith = Smith();
            var start = Of((Iron1, 10), (Wood, 2), (Charcoal, 0));
            var plan = DesignRefinePlanner.Plan(new[] { smith }, start, Cost((Charcoal, 1)), 0);

            Assert.True(plan.IsComplete);
            Assert.Single(plan.Actions);
            Assert.Equal(0, plan.Actions[0].FormulaIndex);
            Assert.Equal(1, Walk(plan, smith, start).Get(Charcoal));
        }

        [Fact]
        public void CrudeToWroughtChain_OreToCrudeToWroughtWithCharcoalFromWood()
        {
            var smith = Smith();
            var start = Of((IronOre, 5), (Wood, 4));
            var plan = DesignRefinePlanner.Plan(new[] { smith }, start, Cost((Iron2, 1)), 0);

            Assert.True(plan.IsComplete);
            var after = Walk(plan, smith, start);
            Assert.True(after.Get(Iron2) >= 1);
            // charcoal -> crude (needs charcoal too) -> charcoal -> wrought: each step is needed, none is spare.
            Assert.Equal(4, plan.Actions.Count);
            Assert.Equal(new[] { 0, 1, 0, 2 }, plan.Actions.Select(a => a.FormulaIndex).ToArray());
        }

        [Fact]
        public void DesignNeedIsAFloorForInputs_CharcoalTheDesignUsesIsNotSpent()
        {
            var smith = Smith();
            // 2 charcoal in stock, the design needs 2 itself and 1 more Wrought: wood must make the charcoal for the step.
            var start = Of((Iron1, 10), (Iron2, 0), (Wood, 2), (Charcoal, 2));
            var plan = DesignRefinePlanner.Plan(new[] { smith }, start, Cost((Iron2, 1), (Charcoal, 2)), 0);

            Assert.True(plan.IsComplete);
            var after = Walk(plan, smith, start);
            Assert.True(after.Get(Charcoal) >= 2);
            Assert.True(after.Get(Iron2) >= 1);
        }

        [Fact]
        public void ReserveIsNotTouchedWhenThePlanStaysAboveIt()
        {
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Playing(), Cost((Iron2, 4)), 3);

            Assert.True(plan.IsComplete);
            Assert.Equal(0, plan.ReserveUsed);
        }

        [Fact]
        public void NoOreMeansNeedsMaterial()
        {
            var start = Of((Charcoal, 5));
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, start, Cost((Iron2, 1)), 0);

            Assert.False(plan.IsComplete);
            Assert.Equal(DesignBlockKind.NeedsMaterial, plan.Block);
            Assert.Equal(IronOre, plan.BlockMaterial);
            Assert.Equal(1, plan.BlockCount);
        }

        [Fact]
        public void TooLittleHardwoodNamesHardwoodAndHowManyMore()
        {
            var start = Of((Wood, 1));
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, start, Cost((Charcoal, 1)), 0);

            Assert.Equal(DesignBlockKind.NeedsMaterial, plan.Block);
            Assert.Equal(Wood, plan.BlockMaterial);
            Assert.Equal(1, plan.BlockCount);
        }

        [Fact]
        public void HardwoodTheDesignItselfNeedsIsNotUsedForCharcoal()
        {
            var start = Of((Wood, 2));
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, start, Cost((Charcoal, 1), (Wood, 2)), 0);

            Assert.Equal(DesignBlockKind.NeedsMaterial, plan.Block);
            Assert.Equal(Wood, plan.BlockMaterial);
            Assert.Equal(2, plan.BlockCount);
        }

        [Fact]
        public void NoStaminaIsReportedAsSuch()
        {
            var plan = DesignRefinePlanner.Plan(new[] { Smith(stamina: 0) }, Playing(), Cost((Iron2, 4)), 0);

            Assert.False(plan.IsComplete);
            Assert.Equal(DesignBlockKind.NoStamina, plan.Block);
        }

        [Fact]
        public void StaminaBoundsThePlan()
        {
            // 22 stamina at 6 per step = 2 steps (the game wants more than 10 before each one); 4 missing Wrought cannot be covered.
            var plan = DesignRefinePlanner.Plan(new[] { Smith(stamina: 22) }, Playing(), Cost((Iron2, 6)), 0);

            Assert.False(plan.IsComplete);
            Assert.Equal(DesignBlockKind.NoStamina, plan.Block);
            Assert.True(plan.Actions.Count <= 2);
        }

        [Fact]
        public void BestSmithIsChosenByTheSharedRoutingRule()
        {
            var dear = Smith(cost: 9, id: "dear");
            var cheap = Smith(cost: 4, id: "cheap");
            var plan = DesignRefinePlanner.Plan(new[] { dear, cheap }, Playing(), Cost((Iron2, 3)), 0);

            Assert.Equal("cheap", plan.Actions[0].HeroId);
            Assert.Equal(RefineRoutingReason.LowerCost, plan.Actions[0].Reason);
        }

        [Fact]
        public void StepsCarryTheDesignWhyForTheProofLog()
        {
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Playing(), Cost((Iron2, 4)), 0);

            var line = ProofFormat.ActionGroup("t", "REFINE", "h", "w", 2, 12, 0, plan.Actions[0].Why);
            Assert.Contains("why=design need=Iron2:2", line);
        }

        [Fact]
        public void BlockedByHardwood_CountsTheWholeChainNotTheNextStep()
        {
            // Wrought 2 short, Crude plenty, charcoal 0, Hardwood 1: two charcoal (2 Hardwood each) = 4 Hardwood, 1 held, 3 missing.
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Of((Iron1, 10), (Wood, 1)), Cost((Iron2, 2)), 0);

            Assert.Equal(DesignBlockKind.NeedsMaterial, plan.Block);
            Assert.Equal(Wood, plan.BlockMaterial);
            Assert.Equal(3, plan.BlockCount);
        }

        [Fact]
        public void BlockedByHardwoodAndStamina_StillCountsTheWholeChainAndSaysStaminaToo()
        {
            // 22 stamina = 2 steps, the chain needs 4: the Hardwood deficit is still the whole chain's 3, and stamina is flagged.
            var plan = DesignRefinePlanner.Plan(new[] { Smith(stamina: 22) }, Of((Iron1, 10), (Wood, 1)), Cost((Iron2, 2)), 0);

            Assert.Equal(DesignBlockKind.NeedsMaterial, plan.Block);
            Assert.Equal(Wood, plan.BlockMaterial);
            Assert.Equal(3, plan.BlockCount);
            Assert.True(plan.AlsoNoStamina);
        }

        [Fact]
        public void BlockedByHardwoodWithEnoughStamina_DoesNotFlagStamina()
        {
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Of((Iron1, 10), (Wood, 1)), Cost((Iron2, 2)), 0);

            Assert.False(plan.AlsoNoStamina);
        }

        [Fact]
        public void BlockedByOre_CountsTheWholeChainNotTheNextStep()
        {
            // 5 Wrought from nothing, charcoal ample: 5 Crude = 3 Ore at 2 Crude per Ore (the first step alone would say 1).
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Of((Charcoal, 10)), Cost((Iron2, 5)), 0);

            Assert.Equal(DesignBlockKind.NeedsMaterial, plan.Block);
            Assert.Equal(IronOre, plan.BlockMaterial);
            Assert.Equal(3, plan.BlockCount);
        }

        [Fact]
        public void ARecipeThatOnlyMakesTheMaterialAsAByProductIsNotUsed()
        {
            // Need 1 Crude with Wrought and charcoal in stock: Iron2 x2 + charcoal -> Iron3 + Iron1 would make it, but only by refining Wrought into Steel.
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Of((Iron2, 10), (Charcoal, 5)), Cost((Iron1, 1)), 0);

            Assert.DoesNotContain(plan.Actions, a => a.FormulaIndex == 3);
            Assert.Equal(DesignBlockKind.NeedsMaterial, plan.Block);
            Assert.Equal(IronOre, plan.BlockMaterial);
        }

        [Fact]
        public void NobodyKnowsTheRecipe_IsNotReportedAsNoStamina()
        {
            var smith = new SmithSnapshot("h", "h", 600, 600, 10, 6, new RefineFormulaSnapshot[0], false, false, false);
            var plan = DesignRefinePlanner.Plan(new[] { smith }, Playing(), Cost((Iron2, 4)), 0);

            Assert.Equal(DesignBlockKind.NoRecipe, plan.Block);
        }

        [Fact]
        public void ReserveIsKeptWhenHardwoodCoversIt()
        {
            var smith = Smith();
            var start = Of((Iron1, 143), (Iron2, 2), (Wood, 10), (Charcoal, 5));
            var plan = DesignRefinePlanner.Plan(new[] { smith }, start, Cost((Iron2, 4), (Charcoal, 1)), 5);

            Assert.True(plan.IsComplete);
            Assert.Equal(0, plan.ReserveUsed);
            Assert.Contains(plan.Actions, a => a.FormulaIndex == 0);
            Assert.True(Walk(plan, smith, start).Get(Charcoal) >= 5);
        }

        [Fact]
        public void ReserveIsUsedWhenThereIsNoHardwood()
        {
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Of((Iron1, 143), (Iron2, 2), (Charcoal, 5)), Cost((Iron2, 4), (Charcoal, 1)), 5);

            Assert.True(plan.IsComplete);
            Assert.Equal(2, plan.ReserveUsed);
        }

        [Fact]
        public void ReserveUseIsOnlyTheRestWhenHardwoodCoversPart()
        {
            // Hardwood for one charcoal only: one of the two steps is paid from the reserve.
            var plan = DesignRefinePlanner.Plan(new[] { Smith() }, Of((Iron1, 143), (Iron2, 2), (Wood, 2), (Charcoal, 5)), Cost((Iron2, 4), (Charcoal, 1)), 5);

            Assert.True(plan.IsComplete);
            Assert.Equal(1, plan.ReserveUsed);
        }

        [Fact]
        public void TheCacheKeepsOnePlanPerKey()
        {
            var cache = new DesignPlanCache();
            Func<DesignRefinePlan> make = () => DesignRefinePlanner.Plan(new[] { Smith() }, Playing(), Cost((Iron2, 4)), 0);

            var first = cache.GetOrPlan("a", make);
            var again = cache.GetOrPlan("a", make);
            cache.GetOrPlan("b", make);
            cache.Clear();
            cache.GetOrPlan("b", make);

            Assert.Same(first, again);
            Assert.Equal(3, cache.Plans);
        }

        [Fact]
        public void RunExecutesThePlanAndLogsDesignSteps()
        {
            var smith = Smith();
            var connector = new SmithingRunTests.FakeSmithingConnector(new[] { smith }, new SmeltCandidate[0], Playing());
            var plan = DesignRefinePlanner.Plan(connector.GetSmiths(), connector.GetMaterialStock(), Cost((Iron2, 4), (Charcoal, 1)), 5);

            var outcome = DesignRefineRun.Execute(connector, plan, new SmithingRunTests.NoOpTrace());

            Assert.Equal(2, outcome.Executed);
            Assert.Equal(0, outcome.Refused);
            Assert.Equal(4, connector.GetMaterialStock().Get(Iron2));
            Assert.Equal(3, outcome.MaterialsAfter.Get(Charcoal));
            Assert.Equal(5, outcome.MaterialsBefore.Get(Charcoal));
        }
    }
}
