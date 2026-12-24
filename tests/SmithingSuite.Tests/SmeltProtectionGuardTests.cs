using System;
using System.IO;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Source-text guards for the parts of the smelt rule that live in the UI, Integration and MCM layers, which are
    /// not compiled here.
    /// </summary>
    public sealed class SmeltProtectionGuardTests
    {
        private const string English = "std_smithingsuite_strings.xml";
        private const string German = "std_smithingsuite_strings_de.xml";

        [Fact]
        public void TheConnectorReadsTheNotMerchandiseFlagOfTheItem()
        {
            Assert.Contains("item.NotMerchandise", Source("Integration", "SmithingConnector.cs"));
        }

        [Fact]
        public void BulkStacksKeepWhatIsUntickedInTheOverview()
        {
            Assert.Contains("BulkSmeltSelection.IsKeptByPlayer(item.IsLocked, key, SmithingSession.ExcludedStacks)",
                Source("UI", "BulkActionMixin.cs"));
        }

        [Theory]
        [InlineData(English, "locked", "merchants", "Max Smelt Value")]
        [InlineData(German, "gesperrte", "Händler", "maximale Einschmelzwert")]
        public void TheProtectedCountHintNamesEveryProtectionRule(string language, params string[] phrases)
        {
            // One phrase per block reason: a new reason has to show up in the hint.
            Assert.Equal(phrases.Length, Enum.GetNames(typeof(SmeltBlockReason)).Count(r => r != nameof(SmeltBlockReason.None)));

            string hint = Text("SmithingSuite_Overview_BlockedHint", language);

            Assert.All(phrases, phrase => Assert.Contains(phrase, hint));
        }

        [Theory]
        [InlineData("UI", "BulkActionMixin.cs")]
        [InlineData("Integration", "SmithingBehavior.cs")]
        [InlineData("Integration", "SmithingConnector.cs")]
        public void EveryPlaceThatDecidesUsesThePlayersValueLimit(string folder, string file)
        {
            string source = Source(folder, file);

            Assert.Contains("SmithingBehavior.CreateGuardRules()", source.Replace("CreateGuardRules(),", "SmithingBehavior.CreateGuardRules(),"));
            Assert.DoesNotContain("SmeltGuardRules.Default", source);
        }

        [Fact]
        public void OnlyTheOneFactoryBuildsRulesFromTheConfiguration()
        {
            Assert.DoesNotContain("new SmeltGuardRules(", Source("UI", "BulkActionMixin.cs"));
            Assert.DoesNotContain("new SmeltGuardRules(", Source("Integration", "SmithingConnector.cs"));
        }

        [Fact]
        public void TheValueLimitDefaultsTo10000EverywhereAndIsStillBridgedFromTheModOptions()
        {
            const string initialiser = "MaxSmeltValue { get; set; } = SmeltGuardRules.DefaultMaxSmeltValue;";

            Assert.Equal(10000, SmeltGuardRules.Default.MaxSmeltValue);
            Assert.Contains(initialiser, Source("SmithingSuiteMcmSettings.cs"));
            Assert.Contains("MaxSmeltValue { get; set; } = Logic.SmeltGuardRules.DefaultMaxSmeltValue;",
                Source("SmithingSuiteConfig.cs"));
            Assert.Contains("SmithingSuiteConfig.MaxSmeltValue = s.MaxSmeltValue;", Source("SmithingSuiteMcmSettings.cs"));
        }

        [Theory]
        [InlineData(English, "more than", "locked", "merchants", "0 = no value limit")]
        [InlineData(German, "wertvoller als", "gesperrt", "Händler", "0 = keine Wertgrenze")]
        public void TheValueLimitHintStatesTheWholeRuleAndTheMeaningOfZero(string language, params string[] phrases)
        {
            string hint = Text("SmithingSuite_Mcm_MaxSmeltValue_Hint", language);

            Assert.All(phrases, phrase => Assert.Contains(phrase, hint));
        }

        [Fact]
        public void TheInCodeFallbackOfTheHintIsTheEnglishText()
        {
            string hint = Text("SmithingSuite_Mcm_MaxSmeltValue_Hint", English);
            string text = hint.Split(new[] { "text=\"" }, StringSplitOptions.None)[1].Split('"')[0];

            Assert.Contains("{=SmithingSuite_Mcm_MaxSmeltValue_Hint}" + text + "\"", Source("SmithingSuiteMcmSettings.cs"));
        }

        [Fact]
        public void NoSettingOrTextAboutQualityOrOwnWeaponProtectionIsLeft()
        {
            string[] sources =
            {
                Source("SmithingSuiteMcmSettings.cs"),
                Source("SmithingSuiteConfig.cs"),
                Source("Integration", "SmithingBehavior.cs"),
                Source("Integration", "SmithingLogTrace.cs"),
                Source("Integration", "ProofLog.cs"),
                Source("UI", "Overview", "OverviewTextRenderer.cs"),
                Source("ModuleData", "Languages", English),
                Source("ModuleData", "Languages", "DE", German),
            };
            string[] leftovers =
            {
                "ProtectQuality", "ProtectFromQuality", "KeepCrafted", "KeepPlayerCrafted", "BlockQuality", "BlockCrafted",
                "protected quality", "Protected quality", "crafted weapons", "your own weapons",
                "Geschützte Qualität", "geschützte Qualität", "selbst geschmiedet", "Selbst geschmiedet",
                "eigene geschmiedete", "eigene Waffen",
            };

            foreach (string source in sources)
            {
                Assert.All(leftovers, leftover => Assert.DoesNotContain(leftover, source));
            }
        }

        [Theory]
        [InlineData("SmithingSuite_Bulk_NothingToSmelt")]
        [InlineData("SmithingSuite_Mcm_MaxSmeltValue_Hint")]
        [InlineData("SmithingSuite_Overview_BlockedHint")]
        public void NoSmeltTextClaimsAQualityOrOwnWeaponRule(string id)
        {
            string english = Text(id, English);
            string german = Text(id, "DE", German);

            foreach (string word in new[] { "quality", "Fine", "Masterwork", "you smithed", "or more", "at or above" })
            {
                Assert.DoesNotContain(word, english);
            }

            foreach (string word in new[] { "Qualität", "Fein", "Meisterwerk", "geschmiedet", "ab diesem", "Ab diesem", "ab dem" })
            {
                Assert.DoesNotContain(word, german);
            }
        }

        private static string Text(string id, params string[] file)
        {
            string[] parts = file.Length == 1 && file[0] == German
                ? new[] { "ModuleData", "Languages", "DE", German }
                : new[] { "ModuleData", "Languages" }.Concat(file).ToArray();
            return Source(parts).Split('\n').Single(l => l.Contains("id=\"" + id + "\""));
        }

        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, "src", Path.Combine(parts)));
        }
    }
}
