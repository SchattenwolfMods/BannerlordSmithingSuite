using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// SPEC-SLICE7 D (AC8): locked, player-crafted, Fine+ and above-limit stacks are never
    /// smelted; a limit of 0 blocks nothing; Poor/Inferior/Common stacks are smelted.
    /// </summary>
    public class SmeltGuardTests
    {
        private static SmeltCandidate Stack(
            string stackKey,
            string itemId = "item-sword",
            bool isLocked = false,
            bool isPlayerCrafted = false,
            ItemQualityLevel quality = ItemQualityLevel.Common,
            int value = 100,
            int count = 1,
            bool isNotMerchandise = false)
            => new SmeltCandidate(itemId, itemId, count, isLocked, value, "tpl", false,
                stackKey, SmeltCandidate.VanillaCharcoalDelta, isPlayerCrafted, quality, isNotMerchandise);

        private static SmithSnapshot Smith()
            => new SmithSnapshot("hero-1", "hero-1", stamina: 1000, maxStamina: 1000, smeltEnergyCost: 10);

        [Theory]
        [InlineData(ItemQualityLevel.Poor)]
        [InlineData(ItemQualityLevel.Inferior)]
        [InlineData(ItemQualityLevel.Common)]
        public void Evaluate_OrdinaryQualities_AreNotBlocked(ItemQualityLevel quality)
        {
            Assert.Equal(SmeltBlockReason.None, SmeltGuard.Evaluate(Stack("s", quality: quality), null));
        }

        [Theory]
        [InlineData(ItemQualityLevel.Fine)]
        [InlineData(ItemQualityLevel.Masterwork)]
        [InlineData(ItemQualityLevel.Legendary)]
        public void Evaluate_FineOrBetter_IsBlocked(ItemQualityLevel quality)
        {
            Assert.Equal(SmeltBlockReason.QualityFineOrBetter, SmeltGuard.Evaluate(Stack("s", quality: quality), null));
        }

        [Fact]
        public void Evaluate_LockedAndPlayerCrafted_AreBlocked_LockTakesPrecedence()
        {
            Assert.Equal(SmeltBlockReason.Locked, SmeltGuard.Evaluate(Stack("s", isLocked: true), null));
            Assert.Equal(SmeltBlockReason.PlayerCrafted, SmeltGuard.Evaluate(Stack("s", isPlayerCrafted: true), null));
            Assert.Equal(SmeltBlockReason.Locked,
                SmeltGuard.Evaluate(Stack("s", isLocked: true, isPlayerCrafted: true, quality: ItemQualityLevel.Fine), null));
        }

        [Fact]
        public void Evaluate_NotMerchandise_IsBlocked_AfterLockAndPlayerCrafted()
        {
            // Tournament prizes and noble swords: shops never sell them, a smelt cannot be undone (M1).
            Assert.Equal(SmeltBlockReason.NotMerchandise, SmeltGuard.Evaluate(Stack("s", isNotMerchandise: true), null));
            Assert.Equal(SmeltBlockReason.NotMerchandise,
                SmeltGuard.Evaluate(Stack("s", isNotMerchandise: true, quality: ItemQualityLevel.Fine), new SmeltGuardRules(1)));
            Assert.Equal(SmeltBlockReason.Locked, SmeltGuard.Evaluate(Stack("s", isNotMerchandise: true, isLocked: true), null));
            Assert.Equal(SmeltBlockReason.PlayerCrafted,
                SmeltGuard.Evaluate(Stack("s", isNotMerchandise: true, isPlayerCrafted: true), null));
        }

        [Fact]
        public void SimulatedSmelt_KeepsTheNotMerchandiseFlagOfTheStack()
        {
            var state = new RunState(new[] { Smith() }, new[] { Stack("s", count: 3, isNotMerchandise: true) }, TestStock.AmpleCharcoal());

            var after = state.Apply(new SmeltAction("hero-1", "s", "s", SmeltRoutingReason.FallbackNoPerkedSmith));

            Assert.Equal(2, after.Candidates.Single().Count);
            Assert.True(after.Candidates.Single().IsNotMerchandise);
        }

        [Fact]
        public void Evaluate_ValueLimit_BlocksAtOrAboveTheLimit_AndZeroMeansOff()
        {
            var rules = new SmeltGuardRules(maxSmeltValue: 500);

            Assert.Equal(SmeltBlockReason.None, SmeltGuard.Evaluate(Stack("s", value: 499), rules));
            Assert.Equal(SmeltBlockReason.AboveValueLimit, SmeltGuard.Evaluate(Stack("s", value: 500), rules));
            Assert.Equal(SmeltBlockReason.AboveValueLimit, SmeltGuard.Evaluate(Stack("s", value: 100000), rules));
            Assert.Equal(SmeltBlockReason.None, SmeltGuard.Evaluate(Stack("s", value: 100000), new SmeltGuardRules(0)));
            Assert.Equal(SmeltBlockReason.None, SmeltGuard.Evaluate(Stack("s", value: 100000), null));
        }

        [Fact]
        public void Plan_NeverPlansAGuardedStack_ButStillSmeltsTheOrdinaryOnes()
        {
            var candidates = new[]
            {
                Stack("locked", isLocked: true, count: 5),
                Stack("crafted", isPlayerCrafted: true, count: 5),
                Stack("prize", isNotMerchandise: true, count: 5),
                Stack("fine", quality: ItemQualityLevel.Fine, count: 5),
                Stack("masterwork", quality: ItemQualityLevel.Masterwork, count: 5),
                Stack("pricey", value: 5000, count: 5),
                Stack("common", count: 2),
                Stack("poor", quality: ItemQualityLevel.Poor, count: 2),
                Stack("inferior", quality: ItemQualityLevel.Inferior, count: 2),
            };

            var plan = SmeltPlanner.Plan(new[] { Smith() }, candidates, TestStock.AmpleCharcoal(), new SmeltGuardRules(1000));

            Assert.Equal(6, plan.Actions.Count);
            Assert.All(plan.Actions, a => Assert.Contains(a.StackKey, new[] { "common", "poor", "inferior" }));
        }

        [Fact]
        public void Plan_WithLimitZero_DoesNotBlockByValue()
        {
            var plan = SmeltPlanner.Plan(new[] { Smith() }, new[] { Stack("pricey", value: 5000, count: 3) },
                TestStock.AmpleCharcoal(), new SmeltGuardRules(0));

            Assert.Equal(3, plan.Actions.Count);
        }

        [Fact]
        public void Plan_TwoStacksOfTheSameItem_SmeltsTheUnguardedStackByItsStackKey()
        {
            // Same item id, different modifiers: the action must name the plain stack, so the
            // connector cannot pick up the Fine one ("first matching item" bug, problem 4).
            var fine = Stack("item-sword|fine", quality: ItemQualityLevel.Fine, count: 1);
            var plain = Stack("item-sword", count: 1);

            var plan = SmeltPlanner.Plan(new[] { Smith() }, new[] { fine, plain }, TestStock.AmpleCharcoal(), null);

            var action = Assert.Single(plan.Actions);
            Assert.Equal("item-sword", action.StackKey);
            Assert.Equal("item-sword", action.ItemId);
        }

        [Fact]
        public void LegacyConstructor_DefaultsToVanillaCharcoalCost_AndStackKeyToItemId()
        {
            var candidate = new SmeltCandidate("item-sword", "Sword", 1, isLocked: false);

            Assert.Equal(-1, candidate.CharcoalDelta);
            Assert.Equal("item-sword", candidate.StackKey);
            Assert.Equal(ItemQualityLevel.Common, candidate.Quality);
            Assert.False(candidate.IsPlayerCrafted);
        }
    }
}
