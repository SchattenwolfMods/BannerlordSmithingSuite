using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// SPEC-SLICE10 AC-S1: the slider's label and hint. The texts are TextObjects (engine), so this checks their
    /// sources: the English string file says exactly the code's fallback, and both languages carry the {SHARE}
    /// value the slider fills in.
    /// </summary>
    public class SliderTextTests
    {
        [Theory]
        [InlineData("SmithingSuite_Overview_SmeltShare")]
        [InlineData("SmithingSuite_Overview_SmeltShareHint")]
        public void EnglishFileMatchesTheFallback_AndBothLanguagesShowTheShare(string id)
        {
            string repo = RepoRoot();
            string languages = Path.Combine(repo, "src", "ModuleData", "Languages");
            string english = Text(Path.Combine(languages, "std_smithingsuite_strings.xml"), id);
            string german = Text(Path.Combine(languages, "DE", "std_smithingsuite_strings_de.xml"), id);

            string renderer = File.ReadAllText(Path.Combine(repo, "src", "UI", "Overview", "OverviewTextRenderer.cs"));
            Match fallback = Regex.Match(renderer, "\"\\{=" + id + "\\}([^\"]*)\"");

            Assert.True(fallback.Success, id + " has no fallback text in OverviewTextRenderer");
            Assert.Equal(fallback.Groups[1].Value, english);
            Assert.Contains("{SHARE}", english);
            Assert.Contains("{SHARE}", german);
            Assert.NotEqual(english, german);
        }

        [Fact]
        public void TheHintExplainsTheOrder_SmeltingFirstThenRefining()
        {
            string english = Text(Path.Combine(RepoRoot(), "src", "ModuleData", "Languages", "std_smithingsuite_strings.xml"),
                "SmithingSuite_Overview_SmeltShareHint");

            Assert.True(english.IndexOf("smelting", StringComparison.Ordinal) < english.IndexOf("refines", StringComparison.Ordinal),
                "the hint names smelting before refining: " + english);
        }

        private static string Text(string file, string id)
        {
            string text = XDocument.Load(file).Descendants("string")
                .Where(e => (string)e.Attribute("id") == id)
                .Select(e => (string)e.Attribute("text")).SingleOrDefault();
            Assert.NotNull(text);
            return text;
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "ModuleData", "Languages", "std_smithingsuite_strings.xml")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return dir.FullName;
        }
    }
}
