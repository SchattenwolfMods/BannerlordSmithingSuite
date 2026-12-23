using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;
using static SmithingSuite.Tests.TestStock;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// SPEC-SLICE7 A (AC1-AC4): vanilla charges one charcoal per smelt, and the mod calls
    /// DoSmelting directly, which does not check - so the planner is where "faster, never cheaper"
    /// is enforced. These pin that a smelt is only planned while the simulated charcoal stays
    /// &gt;= 0, and that missing charcoal is refined from wood out of the same stamina budget.
    /// </summary>
    public class SmeltCharcoalTests
    {
        private static SmithSnapshot Smith(
            string heroId,
            int stamina,
            int smeltEnergyCost = 10,
            int refineEnergyCost = 6,
            int charcoalYield = 1,
            bool hasPracticalSmelter = false)
            => new SmithSnapshot(
                heroId, name: heroId, stamina: stamina, maxStamina: 300,
                smeltEnergyCost: smeltEnergyCost, refineEnergyCost: refineEnergyCost,
                refineFormulas: new[] { WoodToCharcoal(index: 0, charcoalOut: charcoalYield), OreToIron1(index: 1) },
                hasCuriousSmelter: false, hasPracticalSmelter: hasPracticalSmelter, hasPracticalRefiner: false);

        private static SmeltCandidate Candidate(string itemId, int count, int charcoalDelta = SmeltCandidate.VanillaCharcoalDelta)
            => new SmeltCandidate(itemId, itemId, count, isLocked: false, value: 10, templateId: "tpl",
                templateHasUnopenedParts: false, stackKey: itemId, charcoalDelta: charcoalDelta,
                isPlayerCrafted: false, quality: ItemQualityLevel.Common, false);

        [Fact]
        public void Plan_WithNoCharcoalAndNoWood_IsEmpty()
        {
            // AC1 - the exact in-game bug: charcoal 0, plenty of stamina and weapons.
            var smith = Smith("hero-1", stamina: 300);

            var plan = SmeltPlanner.Plan(new[] { smith }, new[] { Candidate("item-sword", 50) }, Of(), null);

            Assert.Empty(plan.Actions);
            Assert.Empty(plan.CharcoalActions);
        }

        [Fact]
        public void Plan_WithCharcoalAndNoWood_PlansAtMostAsManySmeltsAsCharcoal()
        {
            // AC2 - stamina (30 smelts) and supply (50) both exceed the 3 charcoal in stock.
            var smith = Smith("hero-1", stamina: 300);

            var plan = SmeltPlanner.Plan(new[] { smith }, new[] { Candidate("item-sword", 50) }, Of((Charcoal, 3)), null);

            Assert.Equal(3, plan.Actions.Count);
            Assert.Empty(plan.CharcoalActions);
        }

        [Fact]
        public void Plan_DoesNotMutateTheCallersStock()
        {
            var stock = Of((Charcoal, 3), (Wood, 10));

            SmeltPlanner.Plan(new[] { Smith("hero-1", stamina: 300) }, new[] { Candidate("item-sword", 50) }, stock, null);

            Assert.Equal(3, stock.Get(Charcoal));
            Assert.Equal(10, stock.Get(Wood));
        }

        [Fact]
        public void Plan_WithWoodButNoCharcoal_RefinesCharcoalFirstByTheHighestYieldSmith_AndNeverSmeltsBeyondIt()
        {
            // AC3 - hero-plain is listed first (yield 1), hero-maker has CharcoalMaker (yield 3).
            // Wood 4 = two refines. The maker must produce all charcoal, and smelts are bounded by
            // the 2 * 3 = 6 charcoal made, even though stamina and supply allow far more.
            var plain = Smith("hero-plain", stamina: 300, charcoalYield: 1);
            var maker = Smith("hero-maker", stamina: 300, charcoalYield: 3);

            var plan = SmeltPlanner.Plan(new[] { plain, maker }, new[] { Candidate("item-sword", 50) }, Of((Wood, 4)), null);

            Assert.Equal(2, plan.CharcoalActions.Count);
            Assert.All(plan.CharcoalActions, a => Assert.Equal("hero-maker", a.HeroId));
            Assert.All(plan.CharcoalActions, a => Assert.Equal(0, a.FormulaIndex));
            Assert.All(plan.CharcoalActions, a => Assert.Equal(RefineRoutingReason.HigherYield, a.Reason));
            Assert.Equal(6, plan.Actions.Count);
        }

        [Fact]
        public void Plan_CharcoalProducerTie_GoesToTheLowerRefineCost()
        {
            var plain = Smith("hero-plain", stamina: 300, refineEnergyCost: 6, charcoalYield: 3);
            var practical = Smith("hero-practical", stamina: 300, refineEnergyCost: 3, charcoalYield: 3);

            var plan = SmeltPlanner.Plan(new[] { plain, practical }, new[] { Candidate("item-sword", 1) }, Of((Wood, 2)), null);

            var charcoal = Assert.Single(plan.CharcoalActions);
            Assert.Equal("hero-practical", charcoal.HeroId);
            Assert.Equal(RefineRoutingReason.LowerCost, charcoal.Reason);
            Assert.Single(plan.Actions);
        }

        [Fact]
        public void Plan_CharcoalRefinesAndSmeltsTogetherNeverExceedASmithsBudgetedStamina()
        {
            // AC4 - one smith, 30 stamina: refine (6) + 2 smelts (20) = 26; a third smelt would
            // need 36. Charcoal (3 from one refine) is not the binding constraint here.
            var smith = Smith("hero-1", stamina: 30, charcoalYield: 3);

            var plan = SmeltPlanner.Plan(new[] { smith }, new[] { Candidate("item-sword", 50) }, Of((Wood, 100)), null);

            var spent = plan.CharcoalActions.Count * smith.RefineEnergyCost + plan.Actions.Count * smith.SmeltEnergyCost;
            Assert.True(spent <= smith.Stamina, $"planned {spent} stamina, budget {smith.Stamina}");
            Assert.Single(plan.CharcoalActions);
            Assert.Equal(2, plan.Actions.Count);
        }

        [Fact]
        public void Plan_AcrossSeveralSmiths_ChargesEachSmithOnlyItsOwnBudget()
        {
            // AC4, multi-smith: the producer spends refine stamina, so its own smelt capacity drops.
            var smiths = new[]
            {
                Smith("hero-maker", stamina: 26, charcoalYield: 3, hasPracticalSmelter: true),
                Smith("hero-plain", stamina: 20, charcoalYield: 1),
            };

            var plan = SmeltPlanner.Plan(smiths, new[] { Candidate("item-sword", 50) }, Of((Wood, 100)), null);

            foreach (var smith in smiths)
            {
                var spent = plan.CharcoalActions.Count(a => a.HeroId == smith.HeroId) * smith.RefineEnergyCost
                    + plan.Actions.Count(a => a.HeroId == smith.HeroId) * smith.SmeltEnergyCost;
                Assert.True(spent <= smith.Stamina, $"{smith.HeroId}: planned {spent}, budget {smith.Stamina}");
            }

            var charcoalMade = plan.CharcoalActions.Count * 3;
            Assert.True(plan.Actions.Count <= charcoalMade);
            Assert.True(plan.Actions.Count > 0);
        }

        [Fact]
        public void Plan_DoesNotRefineCharcoalWhenNoSmithCouldPayTheSmeltAfterwards()
        {
            // 15 stamina: a refine (6) would leave 9, below the smelt cost (10) - the charcoal
            // would be made for a smelt nobody can pay, so neither is planned.
            var smith = Smith("hero-1", stamina: 15, charcoalYield: 3);

            var plan = SmeltPlanner.Plan(new[] { smith }, new[] { Candidate("item-sword", 5) }, Of((Wood, 100)), null);

            Assert.Empty(plan.CharcoalActions);
            Assert.Empty(plan.Actions);
        }

        [Fact]
        public void Plan_BestProducerWouldLeaveNobodyToSmelt_NextProducerMakesTheCharcoal()
        {
            // hero-maker (CharcoalMaker) ranks first, but its refine (6) would leave 10, which is
            // not above the game's floor, and hero-plain (smelt cost 20) cannot smelt at all - so
            // the best producer fails the "someone can still pay the smelt" check. hero-plain's
            // refine passes it: hero-maker keeps its 16 and smelts once. The planner must not give
            // up after the best producer.
            var maker = Smith("hero-maker", stamina: 16, charcoalYield: 3);
            var plain = Smith("hero-plain", stamina: 12, smeltEnergyCost: 20, charcoalYield: 1);

            var plan = SmeltPlanner.Plan(new[] { maker, plain }, new[] { Candidate("item-sword", 50) }, Of((Wood, 10)), null);

            // hero-maker's producer option failed the check, so nothing viable was compared.
            Assert.Equal(
                new[] { ("hero-plain", 0, RefineRoutingReason.OnlyCandidate) },
                plan.CharcoalActions.Select(a => (a.HeroId, a.FormulaIndex, a.Reason)).ToArray());
            Assert.Equal(new[] { "hero-maker" }, plan.Actions.Select(a => a.HeroId).ToArray());
        }

        [Fact]
        public void Plan_ModdedItemNeedingSeveralBatches_RefinesThemAll_ThenSmeltsOnce()
        {
            // A modded item costing 3 charcoal with a yield-1 producer: three refines per smelt.
            // Wood 10 = five refines: the first smelt gets three, the second would need three more
            // but only two remain possible, so it is not planned and its refines are not either.
            var smith = Smith("hero-1", stamina: 300, charcoalYield: 1);

            var plan = SmeltPlanner.Plan(new[] { smith }, new[] { Candidate("item-heavy", 2, charcoalDelta: -3) }, Of((Wood, 10)), null);

            Assert.Equal(3, plan.CharcoalActions.Count);
            Assert.Single(plan.Actions);
        }

        [Fact]
        public void Plan_ModdedItemNeedingSeveralBatches_IsSkippedWhenStaminaCannotCoverBatchesAndSmelt()
        {
            // 3 refines (18) + 1 smelt (10) = 28 > 25.
            var smith = Smith("hero-1", stamina: 25, charcoalYield: 1);

            var plan = SmeltPlanner.Plan(new[] { smith }, new[] { Candidate("item-heavy", 1, charcoalDelta: -3) }, Of((Wood, 10)), null);

            Assert.Empty(plan.CharcoalActions);
            Assert.Empty(plan.Actions);
        }

        [Fact]
        public void Plan_ManySmithsAndAHugeCharcoalCost_StaysLinear()
        {
            // Twelve smiths who can each make one batch but never smelt, and an item costing 20
            // charcoal: an exhaustive search over producer orders would explode; the greedy check
            // must answer "not coverable" quickly.
            var smiths = Enumerable.Range(0, 12).Select(i => Smith("hero-" + i, stamina: 12, smeltEnergyCost: 20)).ToArray();

            var plan = SmeltPlanner.Plan(smiths, new[] { Candidate("item-huge", 1, charcoalDelta: -20) }, Of((Wood, 100)), null);

            Assert.Empty(plan.CharcoalActions);
            Assert.Empty(plan.Actions);
        }

        [Fact]
        public void Plan_CandidateWithNonNegativeCharcoalDelta_NeedsNoCharcoal()
        {
            var smith = Smith("hero-1", stamina: 100);

            var plan = SmeltPlanner.Plan(new[] { smith }, new[] { Candidate("item-odd", 3, charcoalDelta: 0) }, Of(), null);

            Assert.Equal(3, plan.Actions.Count);
            Assert.Empty(plan.CharcoalActions);
        }

        [Fact]
        public void Plan_PositiveCharcoalDeltaFeedsLaterSmelts()
        {
            // The research-relevant, charcoal-yielding item is planned first; its +1 per smelt is
            // what lets the ordinary item (-1) be smelted at all with an empty charcoal stock.
            var smith = Smith("hero-1", stamina: 1000);
            var yielding = new SmeltCandidate("item-yield", "item-yield", 2, false, 10, "tpl", true,
                stackKey: "item-yield", charcoalDelta: 1, isPlayerCrafted: false, quality: ItemQualityLevel.Common, false);

            var plan = SmeltPlanner.Plan(new[] { smith }, new[] { Candidate("item-sword", 10), yielding }, Of(), null);

            Assert.Equal(2, plan.Actions.Count(a => a.ItemId == "item-yield"));
            Assert.Equal(2, plan.Actions.Count(a => a.ItemId == "item-sword"));
        }
    }
}
