using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>One run tells the player one total line, however many smiths worked.</summary>
    public class RunSummaryLineTests
    {
        private static RunReport ThreeSmithsTwoWorked()
        {
            SmithSnapshot Smith(string id, int stamina) => new SmithSnapshot(id, id, stamina, 100, 10);
            return RunReport.From(
                new[] { Smith("a", 100), Smith("b", 80), Smith("c", 50) },
                new[] { Smith("a", 60), Smith("b", 55), Smith("c", 50) },
                new Dictionary<string, int> { { "a", 3 } },
                new Dictionary<string, int> { { "a", 1 }, { "b", 4 } });
        }

        [Fact]
        public void Several_smiths_are_announced_in_one_line_with_the_totals()
        {
            var lines = new List<string>();

            ThreeSmithsTwoWorked().Announce(lines.Add, r => r.TotalSmelted + "/" + r.TotalRefined + "/" + r.TotalStaminaSpent);

            Assert.Equal(new[] { "3/5/65" }, lines);
        }

        [Fact]
        public void A_run_without_work_announces_nothing()
        {
            var lines = new List<string>();
            var idle = RunReport.From(new SmithSnapshot[0], new SmithSnapshot[0],
                new Dictionary<string, int>(), new Dictionary<string, int>());

            idle.Announce(lines.Add, r => "never");

            Assert.Empty(lines);
        }

        [Theory]
        [InlineData("std_smithingsuite_strings.xml")]
        [InlineData("DE/std_smithingsuite_strings_de.xml")]
        public void The_total_line_is_translated_and_the_per_smith_strings_are_gone(string file)
        {
            Dictionary<string, string> strings = Strings(file);

            Assert.Contains("{WORK}", strings["SmithingSuite_RunSummary"]);
            Assert.Contains("{STAMINA}", strings["SmithingSuite_RunSummary"]);
            Assert.DoesNotContain("SmithingSuite_HeroSummary", strings.Keys);
            Assert.DoesNotContain("SmithingSuite_HeroSummaryDetails", strings.Keys);
        }

        internal static Dictionary<string, string> Strings(string file)
        {
            var dir = new DirectoryInfo(System.AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "ModuleData")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return XDocument.Load(Path.Combine(dir.FullName, "src", "ModuleData", "Languages", file))
                .Descendants("string").ToDictionary(e => (string)e.Attribute("id"), e => (string)e.Attribute("text"));
        }
    }
}
