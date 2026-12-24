using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>Release metadata: module id, version numbers and build-dependent logging defaults. Source-text checks, no game needed.</summary>
    public sealed class ReleaseMetadataTests
    {
        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "SubModule.xml")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(new[] { dir.FullName, "src" }.Concat(parts).ToArray()));
        }

        private static string ModVersion()
        {
            return XDocument.Parse(Source("SmithingSuite.csproj")).Descendants()
                .Single(e => e.Name.LocalName == "ModVersion").Value;
        }

        [Fact]
        public void ModuleId_IsSmithingSuite()
        {
            Assert.Equal("SmithingSuite", XDocument.Parse(Source("SubModule.xml")).Root.Element("Id").Attribute("value").Value);
        }

        [Fact]
        public void ModuleVersion_MatchesCsprojAndAssemblyInfo_AndIsNotTheGameVersion()
        {
            XElement module = XDocument.Parse(Source("SubModule.xml")).Root;
            string version = module.Element("Version").Attribute("value").Value;
            string modVersion = ModVersion();

            Assert.Equal("v1.0.0", version);
            Assert.Equal("v" + modVersion, version);

            string assemblyInfo = Source("Properties", "AssemblyInfo.cs");
            foreach (string attribute in new[] { "AssemblyVersion", "AssemblyFileVersion" })
            {
                Match match = Regex.Match(assemblyInfo, attribute + @"\(""([^""]+)""\)");
                Assert.True(match.Success, attribute + " not found");
                Assert.Equal(modVersion + ".0", match.Groups[1].Value);
            }

            var gameVersions = module.Descendants("DependedModule")
                .Select(e => (string)e.Attribute("DependentVersion"))
                .Where(v => v != null)
                .ToList();
            Assert.NotEmpty(gameVersions);
            Assert.DoesNotContain(version, gameVersions);
        }

        [Fact]
        public void ProofLogDefault_IsOffOnlyInPublicReleaseBuilds()
        {
#if PUBLIC_RELEASE
            Assert.False(BuildDefaults.ProofLogDefault);
#else
            Assert.True(BuildDefaults.ProofLogDefault);
#endif
        }

        [Theory]
        [InlineData("SmithingSuiteConfig.cs", "ProofLog", "Logic.BuildDefaults.ProofLogDefault")]
        [InlineData("SmithingSuiteConfig.cs", "VerboseLogging", "false")]
        public void OptionalLogging_Default(string file, string property, string expected)
        {
            Match match = Regex.Match(Source(file), @"\bbool " + property + @" \{ get; set; \} = ([\w.]+);");

            Assert.True(match.Success, property + " not found in " + file);
            Assert.Equal(expected, match.Groups[1].Value);
        }

        [Fact]
        public void TheModOptionsShowOnlyTheValueLimitAndTravelStamina()
        {
            MatchCollection settings = Regex.Matches(Source("SmithingSuiteMcmSettings.cs"),
                @"\[SettingProperty(?!Group)\w+\((?:.|\n)*?public \w+ (\w+) \{ get; set; \}");

            var names = new System.Collections.Generic.List<string>();
            foreach (Match setting in settings)
            {
                names.Add(setting.Groups[1].Value);
            }

            Assert.Equal(new[] { "MaxSmeltValue", "TravelStaminaEnabled" }, names);
        }
    }
}
