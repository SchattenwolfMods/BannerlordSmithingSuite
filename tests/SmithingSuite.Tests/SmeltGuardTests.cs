using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// The smelt rule: a weapon is kept only if its base value is above Max Smelt Value, the player locked it, or
    /// merchants never sell it. Quality and who smithed it play no part. A limit of 0 means no value limit.
    /// </summary>
    public class SmeltGuardTests
    {
        private const int Cap = 10000;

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
        [InlineData(ItemQualityLevel.Fine)]
        [InlineData(ItemQualityLevel.Masterwork)]
        [InlineData(ItemQualityLevel.Legendary)]
        public void Evaluate_BelowTheLimit_AnyQualityIsSmeltable(ItemQualityLevel quality)
        {
            Assert.Equal(SmeltBlockReason.None,
                SmeltGuard.Evaluate(Stack("s", quality: quality, value: Cap - 1), new SmeltGuardRules(Cap)));
        }

        [Theory]
        [InlineData(ItemQualityLevel.Common)]
        [InlineData(ItemQualityLevel.Legendary)]
        public void Evaluate_BelowTheLimit_ASelfSmithedWeaponIsSmeltable(ItemQualityLevel quality)
        {
            Assert.Equal(SmeltBlockReason.None, SmeltGuard.Evaluate(
                Stack("s", isPlayerCrafted: true, quality: quality, value: Cap - 1), new SmeltGuardRules(Cap)));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void Evaluate_OnlyAValueAboveTheLimitIsKept(bool selfSmithed)
        {
            var rules = new SmeltGuardRules(Cap);

            Assert.Equal(SmeltBlockReason.None,
                SmeltGuard.Evaluate(Stack("s", isPlayerCrafted: selfSmithed, value: Cap), rules));
            Assert.Equal(SmeltBlockReason.AboveValueLimit,
                SmeltGuard.Evaluate(Stack("s", isPlayerCrafted: selfSmithed, value: Cap + 1), rules));
        }

        [Fact]
        public void Evaluate_LimitZero_MeansNoValueLimit()
        {
            Assert.Equal(SmeltBlockReason.None, SmeltGuard.Evaluate(
                Stack("s", isPlayerCrafted: true, quality: ItemQualityLevel.Legendary, value: 1000000),
                new SmeltGuardRules(0)));
        }

        [Fact]
        public void Evaluate_Locked_IsKept_AndTheLockIsReportedFirst()
        {
            var rules = new SmeltGuardRules(Cap);

            Assert.Equal(SmeltBlockReason.Locked, SmeltGuard.Evaluate(Stack("s", isLocked: true), rules));
            Assert.Equal(SmeltBlockReason.Locked,
                SmeltGuard.Evaluate(Stack("s", isLocked: true, isNotMerchandise: true, value: Cap + 1), rules));
        }

        [Fact]
        public void Evaluate_NotMerchandise_IsKeptEvenBelowTheLimit()
        {
            // Tournament prizes and noble swords: shops never sell them, a smelt cannot be undone.
            Assert.Equal(SmeltBlockReason.NotMerchandise,
                SmeltGuard.Evaluate(Stack("s", isNotMerchandise: true), new SmeltGuardRules(Cap)));
            Assert.Equal(SmeltBlockReason.NotMerchandise,
                SmeltGuard.Evaluate(Stack("s", isNotMerchandise: true), new SmeltGuardRules(0)));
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
        public void Plan_KeepsOnlyLockedUnsellableAndAboveTheLimit()
        {
            var candidates = new[]
            {
                Stack("locked", isLocked: true, count: 5),
                Stack("prize", isNotMerchandise: true, count: 5),
                Stack("pricey", value: Cap + 1, count: 5),
                Stack("crafted", isPlayerCrafted: true, value: Cap, count: 2),
                Stack("masterwork", quality: ItemQualityLevel.Masterwork, count: 2),
                Stack("legendary", quality: ItemQualityLevel.Legendary, count: 2),
                Stack("common", count: 2),
            };

            var plan = SmeltPlanner.Plan(new[] { Smith() }, candidates, TestStock.AmpleCharcoal(), new SmeltGuardRules(Cap));

            Assert.Equal(8, plan.Actions.Count);
            Assert.All(plan.Actions, a => Assert.Contains(a.StackKey, new[] { "crafted", "masterwork", "legendary", "common" }));
        }

        [Fact]
        public void Plan_TwoStacksOfTheSameItem_SmeltsTheUnguardedStackByItsStackKey()
        {
            // Same item id, different modifiers: the action must name the free stack, so the
            // connector cannot pick up the locked one ("first matching item" bug, problem 4).
            var locked = Stack("item-sword|fine", isLocked: true, count: 1);
            var plain = Stack("item-sword", count: 1);

            var plan = SmeltPlanner.Plan(new[] { Smith() }, new[] { locked, plain }, TestStock.AmpleCharcoal(), null);

            var action = Assert.Single(plan.Actions);
            Assert.Equal("item-sword", action.StackKey);
            Assert.Equal("item-sword", action.ItemId);
        }

        [Fact]
        public void RulesWithoutExplicitSettings_UseTheDefaultLimit()
        {
            // A smelt cannot be undone, so a caller without rules must not get "no value limit".
            foreach (SmeltGuardRules rules in new[] { null, SmeltGuardRules.Default })
            {
                Assert.Equal(SmeltBlockReason.AboveValueLimit, SmeltGuard.Evaluate(Stack("s", value: Cap + 1), rules));
                Assert.Equal(SmeltBlockReason.None, SmeltGuard.Evaluate(Stack("s", value: Cap), rules));
            }
        }

        [Fact]
        public void TheProofLogNamesTheValueLimitAgainOnlyWhenItChanges()
        {
            var memory = new SmeltRuleMemory();

            Assert.Equal(new[] { "max_smelt_value", "10000" }, memory.Changed(new SmeltGuardRules(Cap)));
            Assert.Null(memory.Changed(new SmeltGuardRules(Cap)));
            Assert.Equal(new[] { "max_smelt_value", "0" }, memory.Changed(new SmeltGuardRules(0)));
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
