using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using SmithingSuite.Advisor;
using SmithingSuite.Config;
using Xunit;

namespace SmithingSuite.Tests
{
    /// The one-time move of the expert values from MCM into SchattenwolfMods\SmithingSuite.json. Temp folders only.
    [CollectionDefinition("static-config", DisableParallelization = true)]
    public sealed class StaticConfigCollection
    {
    }

    [Collection("static-config")]
    public sealed class UserSettingsTests : IDisposable
    {
        private readonly string _configs = Path.Combine(Path.GetTempPath(), "sm-settings-" + Guid.NewGuid().ToString("N"));

        // Every value the old MCM menu stored that no longer is in the menu, each set away from its default.
        private const string OldMcm = @"{
  ""VerboseLogging"": true, ""ProofLog"": false, ""LogToScreen"": true, ""HoldEnterRepeat"": false,
  ""SmeltStaminaSharePercent"": 90, ""MaxSmeltValue"": 10000, ""RefineBalanced"": false,
  ""TargetBarsPerTier"": 100, ""TierCurvePercent"": 80, ""CharcoalReserve"": 7, ""HardwoodReserve"": 50,
  ""OreReserve"": 12, ""TravelStaminaEnabled"": true, ""TravelStaminaMultiplier"": 1.5,
  ""AdvisorFrameBudgetMs"": 12, ""OnFootEffectiveDamageWeight"": 1.1, ""OnFootAttackSpeedWeight"": 1.2,
  ""OnFootReachWeight"": 0.3, ""OnFootHandlingWeight"": 0.6, ""MountedEffectiveDamageWeight"": 1.3,
  ""MountedAttackSpeedWeight"": 0.7, ""MountedReachWeight"": 1.4, ""MountedHandlingWeight"": 0.8,
  ""WaitSmithingEnabled"": true, ""WaitSmithingAlsoSmelt"": true, ""WaitSmithingKeepStamina"": 25
}";

        public UserSettingsTests()
        {
            ResetStatics();
        }

        public void Dispose()
        {
            ResetStatics();
            if (Directory.Exists(_configs))
                Directory.Delete(_configs, true);
        }

        private static void ResetStatics()
        {
            SmithingSuiteConfig.VerboseLogging = false;
            SmithingSuiteConfig.ProofLog = Logic.BuildDefaults.ProofLogDefault;
            SmithingSuiteConfig.HoldEnterRepeat = true;
            SmithingSuiteConfig.SmeltStaminaSharePercent = 50;
            SmithingSuiteConfig.RefineBalanced = true;
            SmithingSuiteConfig.TargetBarsPerTier = 10;
            SmithingSuiteConfig.TierCurvePercent = 100;
            SmithingSuiteConfig.CharcoalReserve = 5;
            SmithingSuiteConfig.HardwoodReserve = 0;
            SmithingSuiteConfig.OreReserve = 0;
            SmithingSuiteConfig.TravelStaminaMultiplier = 1.0f;
            SmithingSuiteConfig.AdvisorFrameBudgetMs = 8;
            SmithingSuiteConfig.WaitSmithingEnabled = false;
            SmithingSuiteConfig.WaitSmithingAlsoSmelt = false;
            SmithingSuiteConfig.WaitSmithingKeepStamina = 0;
            SmithingSuiteConfig.AdvisorOnlyCraftable = false;
            SmithingSuiteConfig.SmeltingPaused = false;
            SmithingSuiteConfig.AutomationPaused = false;
            ScoreWeights.OnFootEffectiveDamageWeight = 1.0f;
            ScoreWeights.OnFootAttackSpeedWeight = 1.0f;
            ScoreWeights.OnFootReachWeight = 0.2f;
            ScoreWeights.OnFootHandlingWeight = 0.5f;
            ScoreWeights.MountedEffectiveDamageWeight = 1.0f;
            ScoreWeights.MountedAttackSpeedWeight = 0.4f;
            ScoreWeights.MountedReachWeight = 0.6f;
            ScoreWeights.MountedHandlingWeight = 0.3f;
        }

        private UserConfigFile Start()
        {
            UserConfigFile file = UserConfigFile.Load(_configs, SmithingSuiteUserSettings.ModuleId,
                SmithingSuiteUserSettings.Keys(t => t), SmithingSuiteUserSettings.OldMcmPath(_configs));
            file.Write("header");
            SmithingSuiteUserSettings.Apply(file);
            return file;
        }

        private string WriteOldMcm(string json)
        {
            string path = Path.Combine(_configs, "ModSettings", "Global", "SmithingSuite", "SmithingSuite_v1.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, json);
            return path;
        }

        private static void AssertMigratedValues()
        {
            Assert.True(SmithingSuiteConfig.VerboseLogging);
            Assert.False(SmithingSuiteConfig.ProofLog && Logic.BuildDefaults.ProofLogDefault);
            Assert.False(SmithingSuiteConfig.HoldEnterRepeat);
            Assert.Equal(90, SmithingSuiteConfig.SmeltStaminaSharePercent);
            Assert.False(SmithingSuiteConfig.RefineBalanced);
            Assert.Equal(100, SmithingSuiteConfig.TargetBarsPerTier);
            Assert.Equal(80, SmithingSuiteConfig.TierCurvePercent);
            Assert.Equal(7, SmithingSuiteConfig.CharcoalReserve);
            Assert.Equal(50, SmithingSuiteConfig.HardwoodReserve);
            Assert.Equal(12, SmithingSuiteConfig.OreReserve);
            Assert.Equal(1.5f, SmithingSuiteConfig.TravelStaminaMultiplier);
            Assert.Equal(12, SmithingSuiteConfig.AdvisorFrameBudgetMs);
            Assert.True(SmithingSuiteConfig.WaitSmithingEnabled);
            Assert.True(SmithingSuiteConfig.WaitSmithingAlsoSmelt);
            Assert.Equal(25, SmithingSuiteConfig.WaitSmithingKeepStamina);
            Assert.Equal(new[] { 1.1f, 1.2f, 0.3f, 0.6f, 1.3f, 0.7f, 1.4f, 0.8f }, new[]
            {
                ScoreWeights.OnFootEffectiveDamageWeight, ScoreWeights.OnFootAttackSpeedWeight,
                ScoreWeights.OnFootReachWeight, ScoreWeights.OnFootHandlingWeight,
                ScoreWeights.MountedEffectiveDamageWeight, ScoreWeights.MountedAttackSpeedWeight,
                ScoreWeights.MountedReachWeight, ScoreWeights.MountedHandlingWeight
            });
        }

        [Fact]
        public void The_old_menu_values_survive_the_move_and_MCM_dropping_them()
        {
            string mcm = WriteOldMcm(OldMcm);

            Start();
            AssertMigratedValues();
            Assert.Equal(OldMcm, File.ReadAllText(mcm));

            // MCM's next save keeps only the two settings it still shows.
            File.WriteAllText(mcm, @"{ ""MaxSmeltValue"": 10000, ""TravelStaminaEnabled"": true }");
            ResetStatics();
            Start();
            AssertMigratedValues();
        }

        // MCM stored every value, so 1.2 there is the old default and not a choice of the player.
        [Theory]
        [InlineData("1.2", 0.6f, false)]
        [InlineData("1.4", 1.4f, true)]
        [InlineData("0.6", 0.6f, false)]
        public void An_old_mounted_reach_follows_the_new_default_unless_the_player_changed_it(string stored, float expected, bool written)
        {
            WriteOldMcm(@"{ ""MaxSmeltValue"": 10000, ""MountedReachWeight"": " + stored + " }");

            Start();

            Assert.Equal(expected, ScoreWeights.MountedReachWeight);
            string[] lines = File.ReadAllLines(Path.Combine(_configs, "SchattenwolfMods", "SmithingSuite.json"));
            Assert.Equal(written, lines.Any(l => l.TrimStart().StartsWith("\"MountedReachWeight\"", StringComparison.Ordinal)));
        }

        [Fact]
        public void A_new_player_gets_the_defaults_and_a_file_with_every_expert_value()
        {
            Start();

            Assert.Equal(50, SmithingSuiteConfig.SmeltStaminaSharePercent);
            Assert.False(SmithingSuiteConfig.AutomationPaused);
            Assert.False(SmithingSuiteConfig.VerboseLogging);
            Assert.Equal(Logic.BuildDefaults.ProofLogDefault, SmithingSuiteConfig.ProofLog);
            string text = File.ReadAllText(Path.Combine(_configs, "SchattenwolfMods", "SmithingSuite.json"));
            foreach (string name in new[] { "RefineBalanced", "TargetBarsPerTier", "TierCurvePercent", "CharcoalReserve",
                "HardwoodReserve", "OreReserve", "TravelStaminaMultiplier", "WaitSmithingKeepStamina",
                "HoldEnterRepeat", "AdvisorFrameBudgetMs", "OnFootReachWeight", "MountedHandlingWeight",
                "VerboseLogging", "ProofLog" })
            {
                Assert.Contains("\"" + name + "\"", text);
            }

            // Menu values and button values do not belong into the player's file.
            Assert.DoesNotContain("\"MaxSmeltValue\"", text);
            Assert.DoesNotContain("\"SmeltStaminaSharePercent\"", text);
        }

        [Fact]
        public void The_slider_and_the_wait_toggles_are_kept_across_a_restart()
        {
            UserConfigFile file = Start();
            Assert.True(file.SetInGame("SmeltStaminaSharePercent", 70));
            Assert.True(file.SetInGame("WaitSmithingEnabled", true));
            ResetStatics();

            Start();

            Assert.Equal(70, SmithingSuiteConfig.SmeltStaminaSharePercent);
            Assert.True(SmithingSuiteConfig.WaitSmithingEnabled);
        }

        [Fact]
        public void The_craftable_only_switch_starts_off_and_is_kept_across_a_restart()
        {
            UserConfigFile file = Start();
            Assert.False(SmithingSuiteConfig.AdvisorOnlyCraftable);
            Assert.True(file.SetInGame(SmithingSuiteUserSettings.AdvisorOnlyCraftable, true));
            ResetStatics();

            Start();

            Assert.True(SmithingSuiteConfig.AdvisorOnlyCraftable);
        }

        [Fact]
        public void A_broken_file_stops_automatic_smelting_and_refining_for_the_session()
        {
            string path = Path.Combine(_configs, "SchattenwolfMods", "SmithingSuite.json");
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, "{ \"HardwoodReserve\": ");
            SmithingSuiteConfig.SmeltStaminaSharePercent = 90;

            Start();

            Assert.True(SmithingSuiteConfig.AutomationPaused);
            Assert.Equal(0, SmithingSuiteConfig.EffectiveSmeltSharePercent);
        }
    }
}
