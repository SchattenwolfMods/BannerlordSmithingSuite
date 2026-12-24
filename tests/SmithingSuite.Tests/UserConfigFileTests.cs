// REFERENCE COPY of tests/SpeedTradingTests/UserConfigFileTests.cs (AutoTraderSpeed, commit 8c5bc33).
// Copy as <tests>/UserConfigFileTests.cs; rename "using SmithingSuite.Config;" and the namespace below, remove this header.
// Needs PackageReference Newtonsoft.Json 13.0.3 and the loader as a linked Compile item, see UserConfigFile.reference.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using SmithingSuite.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>The player's config file: creation, one-time takeover of the old MCM values, strict reading.</summary>
    public sealed class UserConfigFileTests : IDisposable
    {
        private const string Module = "TestMod";
        private const string Header = "Test mod - fine tuning\nChanges apply after a restart.";

        private readonly string _configs = Path.Combine(Path.GetTempPath(), "UserConfigFileTests-" + Guid.NewGuid().ToString("N"));

        public void Dispose()
        {
            if (Directory.Exists(_configs))
                Directory.Delete(_configs, true);
        }

        private string Root => Path.Combine(_configs, "SchattenwolfMods");
        private string UserPath => Path.Combine(Root, Module + ".json");
        private string InGamePath => Path.Combine(Root, Module + ".ingame.json");
        private string TemplatePath => Path.Combine(Root, "Vorlagen", Module + ".json");
        private string BackupPath => Path.Combine(Root, "Vorlagen", Module + ".mcm-alt.json");
        private string McmPath => Path.Combine(_configs, "ModSettings", "Global", Module, Module + "_v1.json");

        private static List<UserConfigKey> Keys()
        {
            return new List<UserConfigKey>
            {
                UserConfigKey.Bool("ShowMessage", true, () => "Show a message."),
                UserConfigKey.Int("MaxValue", 0, 0, 100000, () => "Highest value."),
                UserConfigKey.Number("Weight", 1.0, 0.0, 3.0, () => "A weight."),
                UserConfigKey.Choice("Mode", "off", new[] { "off", "sellOnly", "buyAndSell" }, () => "What to do."),
            };
        }

        private static UserConfigKey SliderKey()
        {
            return UserConfigKey.Int("Share", 50, 0, 100, () => "Set by a slider in game.").ButtonValue();
        }

        private UserConfigFile Load(List<UserConfigKey> keys = null)
        {
            return UserConfigFile.Load(_configs, Module, keys ?? Keys(), McmPath);
        }

        private static void Put(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        private static JObject Json(string path)
        {
            return JObject.Parse(File.ReadAllText(path));
        }

        private static string Log(UserConfigFile config)
        {
            return string.Join("\n", config.DrainLog());
        }

        private static void AssertDefaults(UserConfigFile config)
        {
            Assert.True(config.GetBool("ShowMessage"));
            Assert.Equal(0, config.GetInt("MaxValue"));
            Assert.Equal(1.0, config.GetNumber("Weight"));
            Assert.Equal("off", config.GetChoice("Mode"));
        }

        // --- creating the file ----------------------------------------------

        [Fact]
        public void FirstStart_WritesNothingBeforeTheMainMenu()
        {
            UserConfigFile config = Load();

            AssertDefaults(config);
            Assert.Null(config.BrokenFile);
            Assert.False(File.Exists(UserPath));
            Assert.False(File.Exists(TemplatePath));
        }

        [Fact]
        public void Write_CreatesFileAndTemplate_WithEveryKeyCommentedOut()
        {
            Assert.True(Load().Write(Header));

            string text = File.ReadAllText(UserPath);
            Assert.Equal(text, File.ReadAllText(TemplatePath));
            Assert.Empty(Json(UserPath).Properties());
            Assert.StartsWith("// Test mod - fine tuning\r\n// Changes apply after a restart.\r\n{", text);
            Assert.Contains("  // Show a message.\r\n  // true | false\r\n  // \"ShowMessage\": true,\r\n", text);
            Assert.Contains("  // 0 .. 100000\r\n  // \"MaxValue\": 0,\r\n", text);
            Assert.Contains("  // \"Weight\": 1.0,\r\n", text);
            Assert.Contains("  // \"off\" | \"sellOnly\" | \"buyAndSell\"\r\n  // \"Mode\": \"off\",\r\n", text);
            Assert.Empty(Directory.GetFiles(Root, "*.tmp", SearchOption.AllDirectories));
            Assert.False(File.Exists(InGamePath));
        }

        [Fact]
        public void Write_UncommentedLines_AreAValidFileWithTheDefaults()
        {
            Load().Write(Header);
            string[] names = Keys().Select(k => k.Name).ToArray();
            IEnumerable<string> lines = File.ReadAllLines(UserPath).Select(l =>
                names.Any(n => l.StartsWith("  // \"" + n + "\": ")) ? l.Replace("  // ", "  ") : l);
            File.WriteAllLines(UserPath, lines);

            UserConfigFile config = Load();

            Assert.Equal(4, Json(UserPath).Count);
            Assert.Null(config.BrokenFile);
            AssertDefaults(config);
            Assert.Equal("", Log(config));
        }

        [Fact]
        public void Write_UsesADecimalPoint_InAGermanCulture()
        {
            CultureInfo before = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Put(McmPath, "{ \"Weight\": 0.5 }");
                Load().Write(Header);

                Assert.Contains("  \"Weight\": 0.5,\r\n", File.ReadAllText(UserPath));
                Assert.Equal(0.5, Load().GetNumber("Weight"));
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }
        }

        [Fact]
        public void ModWithoutFileValues_CreatesNoFile()
        {
            Assert.True(Load(new List<UserConfigKey>()).Write(Header));

            Assert.False(Directory.Exists(Root));
        }

        [Fact]
        public void Write_LeavesAnExistingFileUntouched_AndRefreshesTheTemplate()
        {
            const string mine = "// my own notes\n{ \"MaxValue\": 7 }";
            Put(UserPath, mine);
            Put(TemplatePath, "// old template\n{ }");

            Load().Write(Header);

            Assert.Equal(mine, File.ReadAllText(UserPath));
            Assert.Contains("\"ShowMessage\"", File.ReadAllText(TemplatePath));
        }

        // --- reading ---------------------------------------------------------

        [Fact]
        public void Read_ActiveValuesApply_MissingKeysUseTheDefault_BomIsAccepted()
        {
            Directory.CreateDirectory(Root);
            File.WriteAllText(UserPath, "// c\n{\n /* c */ \"MaxValue\": 10000,\n \"Weight\": 2,\n \"Mode\": \"buyAndSell\",\n}", new UTF8Encoding(true));

            UserConfigFile config = Load();

            Assert.Null(config.BrokenFile);
            Assert.Equal(10000, config.GetInt("MaxValue"));
            Assert.Equal(2.0, config.GetNumber("Weight"));
            Assert.Equal("buyAndSell", config.GetChoice("Mode"));
            Assert.Equal(2, config.GetChoiceIndex("Mode"));
            Assert.True(config.GetBool("ShowMessage"));
            Assert.Equal("ShowMessage=true MaxValue=10000 Weight=2.0 Mode=\"buyAndSell\"", config.DescribeValues());
        }

        [Theory]
        [InlineData("{\n \"MaxValue\": 5\n \"ShowMessage\": false\n}", 3)]
        [InlineData("{\n \"Weight\": 0,5,\n}", 2)]
        [InlineData("{\n}\n\"MaxValue\": 5", 3)]
        [InlineData("{ }{ \"MaxValue\": 5 }", 1)]
        [InlineData("{\n \"MaxValue\": 5,", 2)]
        [InlineData("[ 1 ]", 1)]
        [InlineData("", 0)]
        public void BrokenFile_IsKept_DefaultsApply_AndTheLineIsLogged(string content, int line)
        {
            Put(UserPath, content);
            Put(McmPath, "{ \"MaxValue\": 10000 }");

            UserConfigFile config = Load();
            config.Write(Header);

            Assert.Equal(UserPath, config.BrokenFile);
            AssertDefaults(config);
            Assert.Null(config.TakeoverValues);
            Assert.Contains("line " + line, Log(config));
            Assert.Equal(content, File.ReadAllText(UserPath));
            Assert.False(File.Exists(BackupPath));
        }

        [Theory]
        [InlineData("ShowMessage", "\"false\"")]
        [InlineData("ShowMessage", "0")]
        [InlineData("ShowMessage", "null")]
        [InlineData("MaxValue", "90.7")]
        [InlineData("MaxValue", "\"90\"")]
        [InlineData("MaxValue", "-1")]
        [InlineData("MaxValue", "100001")]
        [InlineData("MaxValue", "99999999999999999999")]
        [InlineData("Weight", "\"0,5\"")]
        [InlineData("Weight", "3.5")]
        [InlineData("Weight", "NaN")]
        [InlineData("Weight", "true")]
        [InlineData("Mode", "1")]
        [InlineData("Mode", "\"SellOnly\"")]
        [InlineData("Mode", "[\"off\"]")]
        public void InvalidValue_FallsBackForThatKeyOnly(string key, string value)
        {
            string other = key == "MaxValue" ? "\"Weight\": 2.0" : "\"MaxValue\": 7";
            Put(UserPath, "{ \"" + key + "\": " + value + ", " + other + " }");

            UserConfigFile config = Load();

            Assert.Null(config.BrokenFile);
            string expected = new Dictionary<string, string>
            {
                { "ShowMessage", "true" }, { "MaxValue", "0" }, { "Weight", "1.0" }, { "Mode", "\"off\"" },
            }[key];
            Assert.Contains(key + "=" + expected, config.DescribeValues());
            Assert.Contains(other.Replace("\"", "").Replace(": ", "="), config.DescribeValues());
            Assert.Contains("'" + key + "'", Log(config));
        }

        [Fact]
        public void UnknownKey_IsIgnoredWithOneLogLine()
        {
            Put(UserPath, "{ \"Gone\": 1 }");

            UserConfigFile config = Load();

            AssertDefaults(config);
            Assert.Single(config.DrainLog(), l => l.Contains("'Gone'"));
        }

        [Fact]
        public void RenamedKey_OldFileKeyApplies_UntilTheNewOneIsThere()
        {
            List<UserConfigKey> keys = Keys();
            keys[1].RenamedFrom("MaxSmeltValue");
            Put(UserPath, "{ \"MaxSmeltValue\": 500 }");

            UserConfigFile oldOnly = Load(keys);
            Assert.Equal(500, oldOnly.GetInt("MaxValue"));
            Assert.Single(oldOnly.DrainLog(), l => l.Contains("MaxSmeltValue"));

            Put(UserPath, "{ \"MaxSmeltValue\": 500, \"MaxValue\": 9 }");
            UserConfigFile both = Load(keys);
            Assert.Equal(9, both.GetInt("MaxValue"));
            Assert.Single(both.DrainLog(), l => l.Contains("MaxSmeltValue"));
        }

        // --- one-time takeover ----------------------------------------------

        [Fact]
        public void Takeover_CopiesTheMcmFile_AndActivatesOnlyValuesThatDifferFromTheDefault()
        {
            const string mcm = "{\n  \"ShowMessage\": true,\n  \"MaxValue\": 10000,\n  \"Weight\": 1.0,\n  \"Mode\": 2,\n  \"StaysInMenu\": 3\n}";
            Put(McmPath, mcm);

            UserConfigFile config = Load();

            Assert.Equal(mcm, File.ReadAllText(BackupPath));
            Assert.False(File.Exists(UserPath));
            Assert.Equal(10000, config.GetInt("MaxValue"));
            Assert.Equal("buyAndSell", config.GetChoice("Mode"));
            Assert.Equal(3, (int)config.TakeoverValues["StaysInMenu"]);

            Assert.True(config.Write(Header));

            JObject written = Json(UserPath);
            Assert.Equal(new[] { "MaxValue", "Mode" }, written.Properties().Select(p => p.Name));
            Assert.Equal("buyAndSell", (string)written["Mode"]);
            // The default stays visible below the active line.
            Assert.Contains("  \"MaxValue\": 10000,\r\n  // \"MaxValue\": 0,\r\n", File.ReadAllText(UserPath));
            Assert.Empty(Json(TemplatePath).Properties());
            Assert.Equal(mcm, File.ReadAllText(McmPath));

            UserConfigFile next = Load();
            Assert.Null(next.TakeoverValues);
            Assert.Equal(10000, next.GetInt("MaxValue"));
        }

        [Fact]
        public void Takeover_MergesOldKeys_AndDropsAnInvalidOldValue()
        {
            List<UserConfigKey> keys = Keys();
            keys[3].MergedFrom(old => (bool)old["Buy"] ? 2 : (bool)old["Sell"] ? 1 : 0, "Buy", "Sell");
            Put(McmPath, "{ \"Buy\": false, \"Sell\": true, \"Weight\": 99 }");

            UserConfigFile config = Load(keys);

            Assert.Equal("sellOnly", config.GetChoice("Mode"));
            Assert.Equal(1.0, config.GetNumber("Weight"));
            Assert.Contains("'Weight'", Log(config));
        }

        [Fact]
        public void Takeover_DoesNotReturn_AfterTheFileWasDeletedToReset()
        {
            Put(McmPath, "{ \"MaxValue\": 10000 }");
            Load().Write(Header);
            File.Delete(UserPath);

            UserConfigFile config = Load();
            config.Write(Header);

            Assert.Null(config.TakeoverValues);
            AssertDefaults(config);
            Assert.Empty(Json(UserPath).Properties());
        }

        [Fact]
        public void Takeover_Retried_ReadsTheFirstBackup_AndNeverOverwritesIt()
        {
            Put(McmPath, "{ \"MaxValue\": 10000 }");
            Load();
            // The game ended before the main menu, or writing failed, and MCM has dropped the moved key since.
            Put(McmPath, "{ }");

            UserConfigFile config = Load();

            Assert.Equal(10000, config.GetInt("MaxValue"));
            Assert.Equal("{ \"MaxValue\": 10000 }", File.ReadAllText(BackupPath));
        }

        [Fact]
        public void Takeover_FailedWrite_LeavesNoTemplate_SoItRunsAgain()
        {
            Put(McmPath, "{ \"MaxValue\": 10000 }");
            Directory.CreateDirectory(UserPath + ".tmp");
            UserConfigFile config = Load();

            Assert.False(config.Write(Header));

            Assert.False(File.Exists(UserPath));
            Assert.False(File.Exists(TemplatePath));
            Assert.Contains("could not", Log(config));
        }

        [Fact]
        public void Takeover_IsComplete_WhenOnlyTheTemplateCannotBeWritten()
        {
            Put(McmPath, "{ \"MaxValue\": 10000 }");
            Directory.CreateDirectory(TemplatePath + ".tmp");
            UserConfigFile config = Load();

            // The file marks the takeover as done, so false (= it runs again) would be wrong.
            Assert.True(config.Write(Header));

            Assert.Equal(10000, (int)Json(UserPath)["MaxValue"]);
            Assert.Contains("could not write", Log(config));
        }

        [Fact]
        public void Takeover_UnreadableMcmContent_IsReportedAsBroken_AndTheFileIsStillCreated()
        {
            Put(McmPath, "{ \"MaxValue\": ");

            UserConfigFile config = Load();

            Assert.Equal(McmPath, config.BrokenFile);
            Assert.Null(config.TakeoverValues);
            AssertDefaults(config);
            Assert.True(config.Write(Header));
            Assert.True(File.Exists(UserPath));
            Assert.Equal("{ \"MaxValue\": ", File.ReadAllText(McmPath));
        }

        [Fact]
        public void Takeover_LockedMcmFile_WritesNothing_AndRunsAgainNextStart()
        {
            Put(McmPath, "{ \"MaxValue\": 10000 }");
            using (new FileStream(McmPath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                UserConfigFile config = Load();

                Assert.Equal(McmPath, config.BrokenFile);
                Assert.False(config.Write(Header));
                Assert.False(File.Exists(UserPath));
                Assert.False(File.Exists(TemplatePath));
            }

            Assert.Equal(10000, Load().GetInt("MaxValue"));
        }

        // --- later releases --------------------------------------------------

        [Fact]
        public void NewKey_IsLogged_AndAnOldMenuValueIsNamed_WithoutChangingTheFile()
        {
            Load(Keys().Take(1).ToList()).Write(Header);
            string before = File.ReadAllText(UserPath);
            Put(McmPath, "{ \"MaxValue\": 10000, \"Weight\": 1.0 }");

            UserConfigFile config = Load();
            config.Write(Header);

            string log = Log(config);
            Assert.Contains("'MaxValue'", log);
            Assert.Contains("'Weight'", log);
            Assert.DoesNotContain("'ShowMessage'", log);
            Assert.Equal(new[] { "MaxValue=10000" }, config.MissedOldValues);
            Assert.Equal(0, config.GetInt("MaxValue"));
            Assert.Equal(before, File.ReadAllText(UserPath));
            Assert.Contains("\"MaxValue\"", File.ReadAllText(TemplatePath));

            UserConfigFile next = Load();
            Assert.Empty(next.MissedOldValues);
            Assert.Equal("", Log(next));
        }

        // --- values set by a button (.ingame.json) ----------------------------

        private static List<UserConfigKey> KeysWithSlider()
        {
            List<UserConfigKey> keys = Keys();
            keys.Add(SliderKey());
            return keys;
        }

        [Fact]
        public void ButtonValue_IsTakenOverIntoTheInGameFile_NotIntoTheUserFile()
        {
            Put(McmPath, "{ \"Share\": 90, \"MaxValue\": 5 }");

            UserConfigFile config = Load(KeysWithSlider());
            config.Write(Header);

            Assert.Equal(90, (int)Json(InGamePath)["Share"]);
            Assert.DoesNotContain("Share", File.ReadAllText(UserPath));
            Assert.DoesNotContain("Share", File.ReadAllText(TemplatePath));
            Assert.Equal(90, Load(KeysWithSlider()).GetInt("Share"));
        }

        [Fact]
        public void SetInGame_Persists_AndASecondTakeoverKeepsIt()
        {
            Put(McmPath, "{ \"Share\": 90 }");
            UserConfigFile config = Load(KeysWithSlider());
            config.Write(Header);

            Assert.True(config.SetInGame("Share", 30));
            Assert.Equal(30, config.GetInt("Share"));
            File.Delete(UserPath);
            File.Delete(TemplatePath);

            UserConfigFile next = Load(KeysWithSlider());
            next.Write(Header);
            Assert.Equal(30, next.GetInt("Share"));
            Assert.Equal(30, (int)Json(InGamePath)["Share"]);
        }

        [Fact]
        public void SetInGame_RejectsAnInvalidValue_AndFileKeys()
        {
            UserConfigFile config = Load(KeysWithSlider());

            Assert.False(config.SetInGame("Share", 101));
            Assert.False(config.SetInGame("MaxValue", 1));

            Assert.Equal(50, config.GetInt("Share"));
            Assert.False(File.Exists(InGamePath));
        }

        [Fact]
        public void BrokenInGameFile_IsReportedAndNeverOverwritten()
        {
            Put(InGamePath, "{ \"Share\": ");

            UserConfigFile config = Load(KeysWithSlider());
            config.Write(Header);

            Assert.Equal(InGamePath, config.BrokenFile);
            Assert.False(config.SetInGame("Share", 30));
            Assert.Equal(30, config.GetInt("Share"));
            Assert.Equal("{ \"Share\": ", File.ReadAllText(InGamePath));
        }

        [Fact]
        public void ModWithOnlyButtonValues_TakesOverOnce()
        {
            var keys = new List<UserConfigKey> { SliderKey() };
            Put(McmPath, "{ \"Share\": 90 }");
            Load(keys).Write(Header);

            UserConfigFile next = Load(keys);

            Assert.Null(next.TakeoverValues);
            Assert.Equal(90, next.GetInt("Share"));
            Assert.False(File.Exists(UserPath));
        }
    }
}
