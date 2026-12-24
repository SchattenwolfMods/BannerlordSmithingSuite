using System;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// The approved message cuts (review 2026-12-24, section 4). The engine-bound layers are not compiled
    /// here, so this reads the sources and the language files.
    /// </summary>
    public sealed class MessageCutTests
    {
        private const string English = "std_smithingsuite_strings.xml";
        private const string German = "std_smithingsuite_strings_de.xml";

        [Theory]
        [InlineData("SmithingSuite_ActionsRefused")]
        [InlineData("SmithingSuite_Overview_StatusRefused")]
        [InlineData("SmithingSuite_Overview_StatusFailed")]
        [InlineData("SmithingSuite_WaitSummary_Tier")]
        [InlineData("SmithingSuite_WaitSummary_Tiers")]
        [InlineData("SmithingSuite_Advisor_Msg_NothingBetter")]
        [InlineData("SmithingSuite_Advisor_Msg_NoOrderMatch")]
        [InlineData("SmithingSuite_Advisor_Msg_NoDesign")]
        [InlineData("SmithingSuite_Advisor_Msg_NoPartForUsage")]
        [InlineData("SmithingSuite_Advisor_Msg_Cancelled")]
        [InlineData("SmithingSuite_Advisor_Msg_WeightsZero")]
        public void A_cut_message_is_gone_from_both_languages_and_the_code(string id)
        {
            Assert.DoesNotContain("\"" + id + "\"", Source("ModuleData", "Languages", English));
            Assert.DoesNotContain("\"" + id + "\"", Source("ModuleData", "Languages", "DE", German));
            Assert.DoesNotContain("{=" + id + "}", AllCode());
        }

        [Theory]
        [InlineData("SmithingSuite_RunFailed", "Smithing did not finish as planned.", "Das Schmieden lief nicht wie geplant.")]
        [InlineData("SmithingSuite_Advisor_Msg_NoBetter", "No better design: {REASON}", "Kein besserer Entwurf: {REASON}")]
        public void The_merged_line_reads_the_same_in_the_english_file_and_the_code(string id, string english, string german)
        {
            Assert.Equal(english, Text(id, English));
            Assert.Equal(german, Text(id, German));
            Assert.Contains("\"{=" + id + "}" + english + "\"", AllCode());
        }

        [Theory]
        [InlineData("Integration", "SmithingBehavior.cs")]
        [InlineData("Integration", "DesignMissingRunner.cs")]
        [InlineData("UI", "Overview", "SmithyOverviewVM.cs")]
        public void A_refused_run_shows_the_one_line_and_logs_the_count(params string[] file)
        {
            Assert.Contains("RefusedRunMessage(outcome)", Source(file));
        }

        [Fact]
        public void The_refusal_details_reach_the_log_whatever_the_settings()
        {
            string body = Block(Source("Integration", "SmithingBehavior.cs"), "internal static string RefusedRunMessage(RunOutcome outcome)");

            Assert.Contains("SmithingLog.Error(", body);
            Assert.Contains("outcome.Refused", body);
            Assert.Contains("return RunFailedMessage();", body);
        }

        [Theory]
        [InlineData("NothingBetter")]
        [InlineData("NoOrderMatch")]
        [InlineData("NothingBuildable")]
        [InlineData("NoUnlockedParts")]
        [InlineData("NoPartsForUsage")]
        public void Every_search_without_a_result_says_no_better_design_and_why(string outcome)
        {
            string message = Block(Source("UI", "AdvisorTextRenderer.cs"), "public static string Message(SuggestDecision decision, string usageName)");
            int start = message.IndexOf("case SuggestOutcome." + outcome + ":", StringComparison.Ordinal);
            Assert.True(start >= 0, "no case for " + outcome);

            int end = message.IndexOf("return ", start, StringComparison.Ordinal);

            Assert.StartsWith("return NoBetter(", message.Substring(end));
        }

        [Fact]
        public void Cancelling_a_search_only_logs()
        {
            string block = Block(Source("UI", "WeaponDesignAdvisorMixin.cs"), "if (_pending != null)\r\n            {\r\n                CancelSearch(\"clicked\")");

            Assert.DoesNotContain("Say(", block);
        }

        [Fact]
        public void All_weights_zero_only_logs()
        {
            string block = Block(Source("UI", "WeaponDesignAdvisorMixin.cs"), "if (weights.AllZero)");

            Assert.Contains("LogNoSearch(\"all weights zero\"", block);
            Assert.DoesNotContain("Say(", block);
        }

        /// <summary>The braces block that starts at or after <paramref name="marker"/>.</summary>
        private static string Block(string source, string marker)
        {
            int start = source.Replace("\r\n", "\n").IndexOf(marker.Replace("\r\n", "\n"), StringComparison.Ordinal);
            source = source.Replace("\r\n", "\n");
            Assert.True(start >= 0, "missing: " + marker);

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

            throw new InvalidOperationException("unbalanced braces after " + marker);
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

        private static string AllCode()
        {
            return string.Concat(new[] { "Advisor", "Integration", "Logic", "UI" }
                .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(SourceRoot(), folder), "*.cs", SearchOption.AllDirectories))
                .Select(File.ReadAllText));
        }

        private static string Source(params string[] parts)
        {
            return File.ReadAllText(Path.Combine(SourceRoot(), Path.Combine(parts)));
        }

        private static string SourceRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            return Path.Combine(dir.FullName, "src");
        }
    }
}
