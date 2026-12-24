using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Every text of the MCM settings page (setting names, hints, group names) must carry a "{=id}" marker,
    /// otherwise it can never be translated. The settings class is not compiled here, so its source is read.
    /// The page title (DisplayName of the settings class) is exempt: MCM does not localise it.
    /// </summary>
    public class McmLocalizationIdTests
    {
        private static readonly Regex Id = new Regex(@"^\{=\w+\}", RegexOptions.Compiled);
        private static readonly Regex SettingName = new Regex("\\bSettingProperty(?!Group)\\w*\\(\\s*(?<arg>\"(?:[^\"\\\\]|\\\\.)*\"|[^,)]+)", RegexOptions.Compiled);
        private static readonly Regex Hint = new Regex("HintText\\s*=\\s*(?<arg>\"(?:[^\"\\\\]|\\\\.)*\"|[^,)]+)", RegexOptions.Compiled);
        private static readonly Regex Group = new Regex("\\bSettingPropertyGroup\\(\\s*(?<arg>\"(?:[^\"\\\\]|\\\\.)*\"|[^,)]+)", RegexOptions.Compiled);
        private static readonly Regex Constant = new Regex("const\\s+string\\s+(?<name>\\w+)\\s*=\\s*(?<arg>\"(?:[^\"\\\\]|\\\\.)*\")", RegexOptions.Compiled);

        private static string Source()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "SmithingSuiteMcmSettings.cs")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, "src", "SmithingSuiteMcmSettings.cs"));
        }

        [Fact]
        public void EverySettingNameHintAndGroupCarriesALocalizationId()
        {
            var source = Source();
            var constants = Constant.Matches(source).Cast<Match>()
                .ToDictionary(m => m.Groups["name"].Value, m => m.Groups["arg"].Value);
            var problems = new List<string>();

            foreach (var pair in new[] { ("name", SettingName), ("hint", Hint), ("group", Group) })
            {
                var matches = pair.Item2.Matches(source);
                // Two settings in one group (thinned menu); a miss of the pattern would otherwise pass silently.
                Assert.Equal(2, matches.Count);
                foreach (Match m in matches)
                {
                    var arg = m.Groups["arg"].Value.Trim();
                    string resolved;
                    if (constants.TryGetValue(arg, out resolved))
                    {
                        arg = resolved;
                    }

                    if (!arg.StartsWith("\"", StringComparison.Ordinal) || !Id.IsMatch(arg.Substring(1)))
                    {
                        problems.Add(pair.Item1 + " without {=id}: " + arg);
                    }
                }
            }

            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        }
    }
}
