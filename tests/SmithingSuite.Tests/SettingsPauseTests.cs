using System;
using System.Collections.Generic;
using System.IO;
using SmithingSuite.Config;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// An unreadable settings file, or a rejected value that protects materials, stops automatic smelting and refining.
    [Collection("static-config")]
    public sealed class SettingsPauseTests : IDisposable
    {
        private const string User = "SmithingSuite.json";
        private const string InGame = "SmithingSuite.ingame.json";

        private readonly string _configs = Path.Combine(Path.GetTempPath(), "sm-pause-" + Guid.NewGuid().ToString("N"));

        public SettingsPauseTests()
        {
            Reset();
        }

        public void Dispose()
        {
            Reset();
            if (Directory.Exists(_configs))
                Directory.Delete(_configs, true);
        }

        private static void Reset()
        {
            SmithingSuiteConfig.AutomationPaused = false;
            SmithingSuiteConfig.SmeltingPaused = false;
            SmithingSuiteConfig.SmeltStaminaSharePercent = 50;
            SmithingSuiteConfig.CharcoalReserve = 5;
            SmithingSuiteConfig.HardwoodReserve = 0;
            SmithingSuiteConfig.OreReserve = 0;
            SmithingSuiteConfig.WaitSmithingKeepStamina = 0;
            SmithingSuiteConfig.TravelStaminaMultiplier = 1.0f;
        }

        private SettingsReport Start(string fileName = null, string content = null)
        {
            if (fileName != null)
            {
                string path = Path.Combine(_configs, "SchattenwolfMods", fileName);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, content);
            }

            UserConfigFile file = UserConfigFile.Load(_configs, SmithingSuiteUserSettings.ModuleId,
                SmithingSuiteUserSettings.Keys(t => t), SmithingSuiteUserSettings.OldMcmPath(_configs));
            return SmithingSuiteUserSettings.Apply(file);
        }

        private static void AssertEverythingPaused()
        {
            Assert.Equal(SettingsPause.SmeltingAndRefining, SmithingSuiteConfig.Pause);
            Assert.Equal(0, SmithingSuiteConfig.EffectiveSmeltSharePercent);
        }

        [Theory]
        [InlineData(User, "{ \"HardwoodReserve\": ")]
        [InlineData(InGame, "not json")]
        public void AnUnreadableFile_PausesSmeltingAndRefining(string fileName, string content)
        {
            SettingsReport report = Start(fileName, content);

            AssertEverythingPaused();
            Assert.Empty(report.InvalidValues);
            Assert.Null(report.InvalidNotice);
        }

        [Theory]
        [InlineData(User, "HardwoodReserve", "250")]
        [InlineData(User, "OreReserve", "-1")]
        [InlineData(User, "CharcoalReserve", "\"50\"")]
        [InlineData(User, "WaitSmithingKeepStamina", "101")]
        [InlineData(InGame, "SmeltStaminaSharePercent", "250")]
        [InlineData(InGame, "SmeltStaminaSharePercent", "\"50\"")]
        public void ARejectedProtectiveValue_PausesBoth_AndIsNamedInTheChatLine(string fileName, string key, string value)
        {
            SettingsReport report = Start(fileName, "{ \"" + key + "\": " + value + " }");

            AssertEverythingPaused();
            Assert.Equal(key + "=" + value + " (" + fileName + ")", Assert.Single(report.InvalidValues));
            ChatNoticeTexts.AssertInBothLanguages(report.InvalidNotice);
            Assert.Contains("neither", report.InvalidNotice);
            Assert.Contains(report.LogLines, line => line.Contains("invalid value " + value + " for '" + key + "'"));
        }

        [Fact]
        public void ARejectedValueThatProtectsNothing_IsNamed_WithoutPausing()
        {
            SettingsReport report = Start(User, "{ \"TravelStaminaMultiplier\": 5 }");

            Assert.Equal(SettingsPause.None, SmithingSuiteConfig.Pause);
            Assert.Equal("TravelStaminaMultiplier=5 (" + User + ")", Assert.Single(report.InvalidValues));
            ChatNoticeTexts.AssertInBothLanguages(report.InvalidNotice);
            Assert.DoesNotContain("neither", report.InvalidNotice);
        }

        [Fact]
        public void SeveralRejectedValues_ShareOneChatLine()
        {
            SettingsReport report = Start(User, "{ \"TravelStaminaMultiplier\": 5, \"OreReserve\": 500 }");

            AssertEverythingPaused();
            Assert.Equal(2, report.InvalidValues.Count);
            Assert.Contains("neither", report.InvalidNotice);
        }

        [Fact]
        public void AValidFile_PausesNothing_AndHasNoChatLine()
        {
            SettingsReport report = Start(User, "{ \"HardwoodReserve\": 20 }");

            Assert.Equal(SettingsPause.None, SmithingSuiteConfig.Pause);
            Assert.Equal(50, SmithingSuiteConfig.EffectiveSmeltSharePercent);
            Assert.Null(report.InvalidNotice);
        }

        [Fact]
        public void TheOneTimeSmeltStepPause_PausesSmeltingOnly()
        {
            SmithingSuiteConfig.SmeltingPaused = true;

            Assert.Equal(SettingsPause.Smelting, SmithingSuiteConfig.Pause);
        }

        [Fact]
        public void TheFixedNotices_ExistInBothLanguages()
        {
            ChatNoticeTexts.AssertInBothLanguages(SettingsReport.BrokenNotice);
            ChatNoticeTexts.AssertInBothLanguages(SettingsReport.PausedRunNotice);
            Assert.Contains("smelted or refined", SettingsReport.BrokenNotice);
        }

        [Fact]
        public void AFailedLoad_PausesBoth_AndHasAChatLine()
        {
            string notice = SmithingSuiteUserSettings.LoadFailed();

            AssertEverythingPaused();
            ChatNoticeTexts.AssertInBothLanguages(notice);
        }

        private static SmithingRunOptions Options(SettingsPause pause) =>
            new SmithingRunOptions(50, SmeltGuardRules.Default, null, pause);

        private static SmithingRunTests.FakeSmithingConnector Party()
        {
            var smith = new SmithSnapshot("a", "a", 100, 100, 10, 6,
                new[] { TestStock.WoodToCharcoal(0), TestStock.OreToIron1(1) });
            var sword = new SmeltCandidate("sword", "sword", 2, false, 10, "tpl", false, "sword",
                new[] { 0, 0, 0, 0, 0, 0, 0, 0, -1 }, false, ItemQualityLevel.Common, false);
            return new SmithingRunTests.FakeSmithingConnector(new[] { smith }, new[] { sword },
                TestStock.Of((TestStock.Charcoal, 20), (TestStock.Wood, 20), (TestStock.IronOre, 20)));
        }

        [Fact]
        public void APausedRun_NeitherSmeltsNorRefines()
        {
            RunPreview free = SmithingRun.Preview(Party(), Options(SettingsPause.None), new SmithingRunTests.NoOpTrace());
            Assert.NotEmpty(free.Refine.Actions);
            Assert.NotEmpty(free.Smelt.Actions);

            RunPreview paused = SmithingRun.Preview(Party(), Options(SettingsPause.SmeltingAndRefining), new SmithingRunTests.NoOpTrace());

            Assert.True(paused.IsEmpty);
        }

        [Fact]
        public void PausedSmeltingAlone_StillRefines()
        {
            RunPreview preview = SmithingRun.Preview(Party(), Options(SettingsPause.Smelting), new SmithingRunTests.NoOpTrace());

            Assert.NotEmpty(preview.Refine.Actions);
            Assert.Empty(preview.Smelt.Actions);
            Assert.Empty(preview.Rest.Actions);
        }

        [Fact]
        public void AFailedInGameSave_IsLoggedAtOnce()
        {
            UserConfigFile file = UserConfigFile.Load(_configs, SmithingSuiteUserSettings.ModuleId,
                SmithingSuiteUserSettings.Keys(t => t), SmithingSuiteUserSettings.OldMcmPath(_configs));
            file.DrainLog();
            // A folder where the file belongs makes every write fail.
            Directory.CreateDirectory(Path.Combine(_configs, "SchattenwolfMods", InGame));
            var log = new List<string>();

            bool saved = SmithingSuiteUserSettings.SetInGame(file, SmithingSuiteUserSettings.SmeltShare, 70, log.Add);

            Assert.False(saved);
            Assert.Contains(log, line => line.Contains("could not write") && line.Contains(InGame));
        }

        [Fact]
        public void TheOverviewTexts_AreInBothLanguages()
        {
            ChatNoticeTexts.AssertInBothLanguages(SettingsReport.OverviewPausedText);
            ChatNoticeTexts.AssertInBothLanguages(SettingsReport.OverviewSmeltPausedText);
        }

        [Fact]
        public void APlanMadeBeforeThePause_IsStale()
        {
            SmithingRunTests.FakeSmithingConnector party = Party();
            RunPreview preview = SmithingRun.Preview(party, new SmithingRunOptions(0, SmeltGuardRules.Default), new SmithingRunTests.NoOpTrace());

            RunOutcome outcome = SmithingRun.Execute(party, preview,
                new SmithingRunOptions(0, SmeltGuardRules.Default, null, SettingsPause.SmeltingAndRefining), new SmithingRunTests.NoOpTrace());

            Assert.True(outcome.IsStale);
        }

        [Fact]
        public void TheRefineOnlyVariant_KeepsThePause()
        {
            SmithingRunOptions refineOnly = Options(SettingsPause.SmeltingAndRefining).WithoutSmelting();

            Assert.Equal(SettingsPause.SmeltingAndRefining, refineOnly.Pause);
            Assert.Equal(0, refineOnly.SmeltSharePercent);
            Assert.True(SmithingRun.Preview(Party(), refineOnly, new SmithingRunTests.NoOpTrace()).IsEmpty);
        }
    }
}
