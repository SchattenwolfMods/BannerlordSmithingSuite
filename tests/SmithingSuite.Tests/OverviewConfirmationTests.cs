using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Smelting cannot be undone, so the overview's run button asks before it runs the plan (PRINZIPIEN
    /// section 4). The UI layer is not compiled here, so this reads the sources.
    /// </summary>
    public sealed class OverviewConfirmationTests
    {
        private const string English = "std_smithingsuite_strings.xml";
        private const string German = "std_smithingsuite_strings_de.xml";

        [Fact]
        public void The_run_button_asks_before_anything_runs()
        {
            string body = Method("public void ExecuteRun()");

            Assert.Contains("InformationManager.ShowInquiry", body);
            Assert.Contains("OverviewTextRenderer.ConfirmTitle", body);
            Assert.Contains("OverviewTextRenderer.ConfirmText(smelts, refines)", body);
            Assert.Contains("ConfirmedByPlayer, DeclinedByPlayer", body);
            Assert.DoesNotContain("RunConfirmed", body);
            Assert.DoesNotContain("SmithingRun.Execute", body);
        }

        [Fact]
        public void Only_yes_runs_the_shown_plan()
        {
            Assert.Contains("RunConfirmed();", Method("private void ConfirmedByPlayer()"));
            Assert.Contains("SmithingRun.Execute(_connector, _preview,", Method("public void RunConfirmed()"));

            string declined = Method("private static void DeclinedByPlayer()");
            Assert.DoesNotContain("RunConfirmed", declined);
            Assert.DoesNotContain("SmithingRun", declined);
        }

        [Theory]
        [InlineData("private void ConfirmedByPlayer()", "confirmation answered yes")]
        [InlineData("private static void DeclinedByPlayer()", "confirmation answered no")]
        [InlineData("public void ExecuteRun()", "confirm shown")]
        public void Each_step_leaves_a_proof_line(string method, string result)
        {
            Assert.Contains("ProofLog.Event(\"UI\", \"button\", \"ExecuteButton\", \"result\", \"" + result + "\"", Method(method));
        }

        [Theory]
        [InlineData("SmithingSuite_Overview_ConfirmTitle")]
        [InlineData("SmithingSuite_Overview_ConfirmText")]
        public void The_english_file_says_what_the_code_falls_back_to(string id)
        {
            string literal = Text(id, English).Replace("\\", "\\\\");

            Assert.Contains("\"{=" + id + "}" + literal + "\"", Source("UI", "Overview", "OverviewTextRenderer.cs"));
        }

        [Theory]
        [InlineData(English, "cannot be undone")]
        [InlineData(German, "nicht rückgängig")]
        public void The_question_counts_both_kinds_and_warns_in_both_languages(string language, string warning)
        {
            string text = Text("SmithingSuite_Overview_ConfirmText", language);

            Assert.Contains("{SMELTS}", text);
            Assert.Contains("{REFINES}", text);
            Assert.Contains(warning, text);
            Assert.NotEmpty(Text("SmithingSuite_Overview_ConfirmTitle", language));
        }

        /// <summary>The braces block that follows a signature in the overview's view model.</summary>
        private static string Method(string signature)
        {
            string source = Source("UI", "Overview", "SmithyOverviewVM.cs");
            int start = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing: " + signature);

            int open = source.IndexOf('{', start);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{')
                {
                    depth++;
                }
                else if (source[i] == '}' && --depth == 0)
                {
                    return source.Substring(open, i - open + 1);
                }
            }

            throw new InvalidOperationException("unbalanced braces after " + signature);
        }

        private static string Text(string id, string language)
        {
            string xml = language == German
                ? Source("ModuleData", "Languages", "DE", German)
                : Source("ModuleData", "Languages", English);
            return XDocument.Parse(xml).Descendants("string")
                .Where(e => (string)e.Attribute("id") == id)
                .Select(e => (string)e.Attribute("text")).Single();
        }

        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            return File.ReadAllText(Path.Combine(dir.FullName, "src", Path.Combine(parts)));
        }
    }
}
