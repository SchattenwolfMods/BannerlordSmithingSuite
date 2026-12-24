using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// The advisor's two tooltips are one sentence under a name, without data rows. They are vanilla's simple hint:
    /// a property tooltip is only as wide as its title and rows, so a lone sentence would be squeezed under the title.
    /// </summary>
    public class AdvisorTooltipTests
    {
        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, Path.Combine(parts)));
        }

        [Fact]
        public void The_tooltips_carry_no_data_rows()
        {
            Assert.DoesNotContain("TooltipProperty", Source("src", "UI", "WeaponDesignAdvisorMixin.cs"));
            foreach (string file in new[] { "std_smithingsuite_strings.xml", "DE/std_smithingsuite_strings_de.xml" })
            {
                Assert.DoesNotContain(RunSummaryLineTests.Strings(file).Keys, id => id.StartsWith("SmithingSuite_Advisor_Row_")
                    || id.StartsWith("SmithingSuite_Advisor_Mode_") || id == "SmithingSuite_Advisor_GoldAmount");
            }
        }

        // The vanilla hint wraps at 200 units, about 31 characters of its 16 pt condensed font; 28 to 34 is the tolerance
        // of that estimate. German is checked up to 40, the width at which "her." stood alone before. Only a rig
        // screenshot shows the real wrap.
        [Theory]
        [InlineData("std_smithingsuite_strings.xml", "SmithingSuite_Advisor_Action", 34)]
        [InlineData("std_smithingsuite_strings.xml", "SmithingSuite_Advisor_ActionOrder", 34)]
        [InlineData("DE/std_smithingsuite_strings_de.xml", "SmithingSuite_Advisor_Action", 40)]
        [InlineData("DE/std_smithingsuite_strings_de.xml", "SmithingSuite_Advisor_ActionOrder", 40)]
        public void The_usual_sentence_does_not_end_with_a_single_word_on_its_own_line(string file, string id, int widest)
        {
            string text = RunSummaryLineTests.Strings(file)[id];

            Assert.All(Enumerable.Range(28, widest - 27), width => Assert.Contains(' ', Wrap(text, width).Last()));
        }

        private static List<string> Wrap(string text, int width)
        {
            var lines = new List<string> { string.Empty };
            foreach (string word in text.Split(' '))
            {
                string line = lines[lines.Count - 1];
                if (line.Length > 0 && line.Length + 1 + word.Length > width)
                {
                    lines.Add(word);
                }
                else
                {
                    lines[lines.Count - 1] = line.Length == 0 ? word : line + " " + word;
                }
            }

            return lines;
        }
    }
}
