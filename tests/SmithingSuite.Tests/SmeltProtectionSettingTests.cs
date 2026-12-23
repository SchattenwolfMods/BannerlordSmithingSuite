using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// The two smelt protection options (protected quality, keep my own crafted weapons): every value against the
    /// resulting block reason. A smelt cannot be undone, so the matrix is spelled out instead of derived.
    /// </summary>
    public sealed class SmeltProtectionSettingTests
    {
        private const SmeltBlockReason Free = SmeltBlockReason.None;
        private const SmeltBlockReason Kept = SmeltBlockReason.ProtectedQuality;

        private static SmeltCandidate Stack(ItemQualityLevel quality = ItemQualityLevel.Common, bool isLocked = false,
            bool isPlayerCrafted = false, bool isNotMerchandise = false, int value = 100)
            => new SmeltCandidate("item-sword", "Sword", 1, isLocked, value, "tpl", false,
                "item-sword", SmeltCandidate.VanillaCharcoalDelta, isPlayerCrafted, quality, isNotMerchandise);

        [Theory]
        [InlineData(SmeltQualityProtection.Fine, Free, Free, Free, Kept, Kept, Kept)]
        [InlineData(SmeltQualityProtection.Masterwork, Free, Free, Free, Free, Kept, Kept)]
        [InlineData(SmeltQualityProtection.Legendary, Free, Free, Free, Free, Free, Kept)]
        [InlineData(SmeltQualityProtection.None, Free, Free, Free, Free, Free, Free)]
        public void EveryProtectionValue_BlocksFromItsQualityUpward(SmeltQualityProtection protection, SmeltBlockReason poor,
            SmeltBlockReason inferior, SmeltBlockReason common, SmeltBlockReason fine, SmeltBlockReason masterwork,
            SmeltBlockReason legendary)
        {
            var rules = new SmeltGuardRules(0, protection);
            var expected = new[] { poor, inferior, common, fine, masterwork, legendary };

            for (int quality = 0; quality < expected.Length; quality++)
            {
                Assert.Equal(expected[quality], SmeltGuard.Evaluate(Stack((ItemQualityLevel)quality), rules));
            }
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(4)]
        [InlineData(99)]
        [InlineData(int.MinValue)]
        public void AnUnknownProtectionValue_FallsBackToTheSaferFine(int stored)
        {
            var rules = new SmeltGuardRules(0, (SmeltQualityProtection)stored);

            Assert.Equal(SmeltQualityProtection.Fine, rules.ProtectFromQuality);
            Assert.Equal(Kept, SmeltGuard.Evaluate(Stack(ItemQualityLevel.Fine), rules));
        }

        [Theory]
        [InlineData(SmeltQualityProtection.Fine)]
        [InlineData(SmeltQualityProtection.Masterwork)]
        [InlineData(SmeltQualityProtection.Legendary)]
        [InlineData(SmeltQualityProtection.None)]
        public void EveryProtectionValue_LeavesTheOtherProtectionsInPlace(SmeltQualityProtection protection)
        {
            foreach (bool keepCrafted in new[] { true, false })
            {
                var rules = new SmeltGuardRules(500, protection, keepCrafted);

                Assert.Equal(SmeltBlockReason.Locked, SmeltGuard.Evaluate(Stack(isLocked: true), rules));
                Assert.Equal(SmeltBlockReason.NotMerchandise, SmeltGuard.Evaluate(Stack(isNotMerchandise: true), rules));
                Assert.Equal(SmeltBlockReason.AboveValueLimit, SmeltGuard.Evaluate(Stack(value: 500), rules));
                Assert.Equal(Free, SmeltGuard.Evaluate(Stack(value: 499), rules));
            }
        }

        [Theory]
        [InlineData(SmeltQualityProtection.Fine)]
        [InlineData(SmeltQualityProtection.Masterwork)]
        [InlineData(SmeltQualityProtection.Legendary)]
        [InlineData(SmeltQualityProtection.None)]
        public void KeepCraftedOn_BlocksOwnWeaponsUnderEveryProtectionValue(SmeltQualityProtection protection)
        {
            var rules = new SmeltGuardRules(0, protection, keepPlayerCrafted: true);

            for (int quality = 0; quality <= (int)ItemQualityLevel.Legendary; quality++)
            {
                Assert.Equal(SmeltBlockReason.PlayerCrafted,
                    SmeltGuard.Evaluate(Stack((ItemQualityLevel)quality, isPlayerCrafted: true), rules));
            }
        }

        [Fact]
        public void KeepCraftedOff_TreatsOwnWeaponsLikeAnyOther()
        {
            var rules = new SmeltGuardRules(500, SmeltQualityProtection.Masterwork, keepPlayerCrafted: false);

            Assert.False(rules.KeepPlayerCrafted);
            Assert.Equal(Free, SmeltGuard.Evaluate(Stack(isPlayerCrafted: true), rules));
            Assert.Equal(Free, SmeltGuard.Evaluate(Stack(ItemQualityLevel.Fine, isPlayerCrafted: true), rules));
            Assert.Equal(Kept, SmeltGuard.Evaluate(Stack(ItemQualityLevel.Masterwork, isPlayerCrafted: true), rules));
            Assert.Equal(SmeltBlockReason.Locked, SmeltGuard.Evaluate(Stack(isPlayerCrafted: true, isLocked: true), rules));
            Assert.Equal(SmeltBlockReason.NotMerchandise,
                SmeltGuard.Evaluate(Stack(isPlayerCrafted: true, isNotMerchandise: true), rules));
            Assert.Equal(SmeltBlockReason.AboveValueLimit, SmeltGuard.Evaluate(Stack(isPlayerCrafted: true, value: 500), rules));
        }

        [Fact]
        public void RulesWithoutExplicitSettings_AreTheStrictest()
        {
            foreach (SmeltGuardRules rules in new[] { null, SmeltGuardRules.Default, new SmeltGuardRules(0) })
            {
                Assert.Equal(Kept, SmeltGuard.Evaluate(Stack(ItemQualityLevel.Fine), rules));
                Assert.Equal(SmeltBlockReason.PlayerCrafted, SmeltGuard.Evaluate(Stack(isPlayerCrafted: true), rules));
            }
        }

        [Fact]
        public void TheOptionDefaultsToMasterwork_AndItsValuesAreTheDropdownPositions()
        {
            Assert.Equal(SmeltQualityProtection.Masterwork, SmeltGuardRules.DefaultQualityProtection);
            Assert.Equal(0, (int)SmeltQualityProtection.Fine);
            Assert.Equal(1, (int)SmeltQualityProtection.Masterwork);
            Assert.Equal(2, (int)SmeltQualityProtection.Legendary);
            Assert.Equal(3, (int)SmeltQualityProtection.None);
        }

        [Fact]
        public void TheProofLogNamesBothEffectiveSettings()
        {
            Assert.Equal(new[] { "protect_quality", "Legendary", "keep_crafted", "off" },
                SmeltRuleMemory.Pairs(new SmeltGuardRules(0, SmeltQualityProtection.Legendary, false)));
            Assert.Equal(new[] { "protect_quality", "Fine", "keep_crafted", "on" },
                SmeltRuleMemory.Pairs(new SmeltGuardRules(0, (SmeltQualityProtection)42)));
        }

        [Fact]
        public void TheProofLogNamesTheSettingsAgainOnlyWhenTheyChange()
        {
            var memory = new SmeltRuleMemory();
            var masterwork = new SmeltGuardRules(0, SmeltQualityProtection.Masterwork);

            Assert.Equal(SmeltRuleMemory.Pairs(masterwork), memory.Changed(masterwork));
            Assert.Null(memory.Changed(new SmeltGuardRules(900, SmeltQualityProtection.Masterwork)));
            Assert.NotNull(memory.Changed(new SmeltGuardRules(0, SmeltQualityProtection.Masterwork, false)));
            Assert.NotNull(memory.Changed(new SmeltGuardRules(0, SmeltQualityProtection.None, false)));
            Assert.Null(memory.Changed(new SmeltGuardRules(0, SmeltQualityProtection.None, false)));
        }
    }
}
