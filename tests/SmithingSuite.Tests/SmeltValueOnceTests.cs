using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using SmithingSuite.Config;
using Xunit;

namespace SmithingSuite.Tests
{
    /// The one-time move of a stored Max Smelt Value of 0 (the old default) to 10000. Temp folders only.
    [Collection("static-config")]
    public sealed class SmeltValueOnceTests : IDisposable
    {
        private readonly string _configs = Path.Combine(Path.GetTempPath(), "sm-once-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> _log = new List<string>();

        public SmeltValueOnceTests()
        {
            SmithingSuiteConfig.SmeltingPaused = false;
        }

        public void Dispose()
        {
            SmithingSuiteConfig.SmeltingPaused = false;
            if (!Directory.Exists(_configs))
                return;
            foreach (string file in Directory.GetFiles(_configs, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);
            Directory.Delete(_configs, true);
        }

        private string Mcm => SmithingSuiteUserSettings.OldMcmPath(_configs);

        private void WriteMcm(string json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Mcm));
            File.WriteAllText(Mcm, json);
        }

        private int StoredValue() => (int)JObject.Parse(File.ReadAllText(Mcm))["MaxSmeltValue"];

        private SmeltValueStep Start() => SmeltValueOnce.Run(_configs, _log.Add);

        [Fact]
        public void A_stored_zero_becomes_ten_thousand_and_the_other_values_stay()
        {
            WriteMcm(@"{ ""MaxSmeltValue"": 0, ""TravelStaminaEnabled"": false, ""HardwoodReserve"": 7 }");

            Assert.Equal(SmeltValueStep.Raised, Start());

            JObject stored = JObject.Parse(File.ReadAllText(Mcm));
            Assert.Equal(10000, (int)stored["MaxSmeltValue"]);
            Assert.False((bool)stored["TravelStaminaEnabled"]);
            Assert.Equal(7, (int)stored["HardwoodReserve"]);
            Assert.True(File.Exists(SmeltValueOnce.MarkerPath(_configs)));
            Assert.False(SmithingSuiteConfig.SmeltingPaused);
            Assert.NotEmpty(_log);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(5000)]
        [InlineData(100000)]
        public void A_stored_value_above_zero_stays_untouched(int value)
        {
            string json = "{ \"MaxSmeltValue\": " + value + " }";
            WriteMcm(json);

            Assert.Equal(SmeltValueStep.Nothing, Start());

            Assert.Equal(json, File.ReadAllText(Mcm));
            Assert.True(File.Exists(SmeltValueOnce.MarkerPath(_configs)));
        }

        [Fact]
        public void A_zero_set_after_the_step_is_kept_across_restarts()
        {
            WriteMcm(@"{ ""MaxSmeltValue"": 0 }");
            Start();
            WriteMcm(@"{ ""MaxSmeltValue"": 0 }");

            Assert.Equal(SmeltValueStep.Nothing, Start());
            Assert.Equal(SmeltValueStep.Nothing, Start());
            Assert.Equal(0, StoredValue());
        }

        [Fact]
        public void A_zero_is_kept_after_the_settings_files_were_deleted_or_rewritten()
        {
            WriteMcm(@"{ ""MaxSmeltValue"": 5000 }");
            UserConfigFile file = UserConfigFile.Load(_configs, SmithingSuiteUserSettings.ModuleId,
                SmithingSuiteUserSettings.Keys(t => t), Mcm);
            file.Write("header");
            Start();

            string root = Path.Combine(_configs, "SchattenwolfMods");
            File.Delete(Path.Combine(root, "SmithingSuite.json"));
            Directory.Delete(Path.Combine(root, "Vorlagen"), true);
            File.Delete(Mcm);
            WriteMcm(@"{ ""MaxSmeltValue"": 0 }");

            Assert.Equal(SmeltValueStep.Nothing, Start());
            Assert.Equal(0, StoredValue());
        }

        [Fact]
        public void A_new_player_keeps_a_zero_set_after_the_first_start()
        {
            Assert.Equal(SmeltValueStep.Nothing, Start());
            Assert.True(File.Exists(SmeltValueOnce.MarkerPath(_configs)));
            Assert.False(File.Exists(Mcm));

            WriteMcm(@"{ ""MaxSmeltValue"": 0 }");

            Assert.Equal(SmeltValueStep.Nothing, Start());
            Assert.Equal(0, StoredValue());
        }

        [Fact]
        public void Without_a_writable_marker_a_zero_is_not_changed_and_nothing_is_smelted()
        {
            WriteMcm(@"{ ""MaxSmeltValue"": 0 }");
            // A folder in the marker's place: the marker cannot be written.
            Directory.CreateDirectory(SmeltValueOnce.MarkerPath(_configs));

            Assert.Equal(SmeltValueStep.Failed, Start());

            Assert.Equal(0, StoredValue());
            Assert.True(SmithingSuiteConfig.SmeltingPaused);
            Assert.Equal(0, SmithingSuiteConfig.EffectiveSmeltSharePercent);
        }

        [Fact]
        public void Without_a_writable_marker_a_value_above_zero_needs_no_pause()
        {
            WriteMcm(@"{ ""MaxSmeltValue"": 500 }");
            Directory.CreateDirectory(SmeltValueOnce.MarkerPath(_configs));

            Assert.Equal(SmeltValueStep.Nothing, Start());

            Assert.False(SmithingSuiteConfig.SmeltingPaused);
        }

        [Fact]
        public void A_value_that_cannot_be_saved_pauses_smelting_and_is_tried_again()
        {
            WriteMcm(@"{ ""MaxSmeltValue"": 0 }");
            File.SetAttributes(Mcm, FileAttributes.ReadOnly);

            Assert.Equal(SmeltValueStep.Failed, Start());
            Assert.True(SmithingSuiteConfig.SmeltingPaused);
            Assert.False(File.Exists(SmeltValueOnce.MarkerPath(_configs)));

            File.SetAttributes(Mcm, FileAttributes.Normal);
            SmithingSuiteConfig.SmeltingPaused = false;

            Assert.Equal(SmeltValueStep.Raised, Start());
            Assert.Equal(10000, StoredValue());
        }

        [Fact]
        public void A_locked_menu_file_pauses_smelting_and_is_checked_at_the_next_start()
        {
            WriteMcm(@"{ ""MaxSmeltValue"": 0 }");
            using (new FileStream(Mcm, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Equal(SmeltValueStep.Failed, Start());
            }

            Assert.True(SmithingSuiteConfig.SmeltingPaused);
            Assert.False(File.Exists(SmeltValueOnce.MarkerPath(_configs)));
            Assert.Equal(SmeltValueStep.Raised, Start());
        }

        [Theory]
        [InlineData(SmeltValueStep.Raised)]
        [InlineData(SmeltValueStep.Failed)]
        public void The_player_gets_one_chat_line_in_both_languages(SmeltValueStep step)
        {
            ChatNoticeTexts.AssertInBothLanguages(SmeltValueOnce.Notice(step));
        }

        [Fact]
        public void Nothing_done_means_no_chat_line()
        {
            Assert.Null(SmeltValueOnce.Notice(SmeltValueStep.Nothing));
        }

        [Fact]
        public void A_broken_menu_file_holds_no_zero_to_change()
        {
            WriteMcm("{ \"MaxSmeltValue\": ");

            Assert.Equal(SmeltValueStep.Nothing, Start());

            Assert.Equal("{ \"MaxSmeltValue\": ", File.ReadAllText(Mcm));
            Assert.True(File.Exists(SmeltValueOnce.MarkerPath(_configs)));
        }
    }
}
