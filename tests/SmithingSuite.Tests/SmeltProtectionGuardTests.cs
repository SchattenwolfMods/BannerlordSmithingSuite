using System;
using System.IO;
using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Source-text guards for the parts of the smelt protection that live in the UI and Integration layers, which are
    /// not compiled here.
    /// </summary>
    public sealed class SmeltProtectionGuardTests
    {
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

        [Fact]
        public void TheOverviewNamesEveryBlockReason()
        {
            string source = Source("UI", "Overview", "OverviewTextRenderer.cs");

            foreach (string reason in Enum.GetNames(typeof(SmeltBlockReason)))
            {
                if (reason != nameof(SmeltBlockReason.None))
                {
                    Assert.Contains("case \"" + reason + "\":", source);
                }
            }
        }

        [Theory]
        [InlineData("UI", "BulkActionMixin.cs", "SmithingBehavior.CreateGuardRules(SmithingSuiteConfig.MaxSmeltValue)")]
        [InlineData("Integration", "SmithingBehavior.cs", "CreateGuardRules(SmithingSuiteConfig.MaxSmeltValue)")]
        [InlineData("Integration", "SmithingConnector.cs", "SmithingBehavior.CreateGuardRules(0)")]
        public void EveryPlaceThatDecidesUsesThePlayersSmeltSettings(string folder, string file, string call)
        {
            string source = Source(folder, file);

            Assert.Contains(call, source);
            Assert.DoesNotContain("SmeltGuardRules.Default", source);
        }

        [Fact]
        public void OnlyTheOneFactoryBuildsRulesFromTheConfiguration()
        {
            Assert.DoesNotContain("new SmeltGuardRules(", Source("UI", "BulkActionMixin.cs"));
            Assert.DoesNotContain("new SmeltGuardRules(", Source("Integration", "SmithingConnector.cs"));

            string factory = Source("Integration", "SmithingBehavior.cs");
            Assert.Contains("SmithingSuiteConfig.ProtectFromQuality, SmithingSuiteConfig.KeepCraftedWeapons", factory);
            Assert.Contains("ProofLog.SmeltRules(rules)", factory);
        }

        [Fact]
        public void TheModOptionsCarryBothSettingsWithTheirDefaults()
        {
            string settings = Source("SmithingSuiteMcmSettings.cs");

            Assert.Contains("(int)SmeltGuardRules.DefaultQualityProtection)", settings);
            Assert.Contains("public bool KeepCraftedWeapons { get; set; } = true;", settings);
            Assert.Contains("SmithingSuiteConfig.ProtectFromQuality = (SmeltQualityProtection)s.ProtectFromQuality.SelectedIndex;", settings);
            Assert.Contains("SmithingSuiteConfig.KeepCraftedWeapons = s.KeepCraftedWeapons;", settings);

            // MCM stores only the position, so the entry order decides which level the player gets.
            var ids = System.Text.RegularExpressions.Regex.Matches(settings, "SmithingSuite_Mcm_ProtectQuality_(Fine|Masterwork|Legendary|None)\\}");
            Assert.Equal("Fine,Masterwork,Legendary,None", string.Join(",", System.Linq.Enumerable.Select(
                System.Linq.Enumerable.Cast<System.Text.RegularExpressions.Match>(ids), m => m.Groups[1].Value)));
            Assert.Contains("public static bool KeepCraftedWeapons { get; set; } = true;", Source("SmithingSuiteConfig.cs"));
        }

        [Fact]
        public void TheConfigLineNamesTheEffectiveSettings()
        {
            Assert.Contains("SmeltRuleMemory.Pairs(", Source("Integration", "ProofLog.cs"));
        }

        [Theory]
        [InlineData("SmithingSuite_Bulk_NothingToSmelt")]
        [InlineData("SmithingSuite_Mcm_MaxSmeltValue_Hint")]
        [InlineData("SmithingSuite_Overview_BlockQuality")]
        public void NoTextClaimsAFixedQualityRule(string id)
        {
            Assert.DoesNotContain("Fine", Text(id, "std_smithingsuite_strings.xml"));
            Assert.DoesNotContain("Fein", Text(id, "DE", "std_smithingsuite_strings_de.xml"));
            Assert.DoesNotContain("feine", Text(id, "DE", "std_smithingsuite_strings_de.xml"), StringComparison.OrdinalIgnoreCase);
        }

        private static string Text(string id, params string[] file)
        {
            var parts = new string[file.Length + 2];
            parts[0] = "ModuleData";
            parts[1] = "Languages";
            file.CopyTo(parts, 2);
            string line = Source(parts).Split('\n').Single(l => l.Contains("id=\"" + id + "\""));
            return line;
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
