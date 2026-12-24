using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Guards the contract between the in-code <c>{=Id}Fallback</c> literals and the
    /// <c>std_smithingsuite_strings.xml</c> entries with the same id. The game resolves the XML text
    /// first, so a placeholder renamed in code but not in the XML (or the reverse) shows up as a raw
    /// <c>{NAME}</c> in front of the player - invisible to every other test because the UI layer is
    /// not compiled here. Reads the repo files by relative path (walks up from the test binary).
    /// </summary>
    public class LocalizationPlaceholderTests
    {
        // "{=Id}text" optionally continued by  + "more text" literals (C# string concatenation).
        private static readonly Regex KeyedLiteral = new Regex(
            "\"\\{=(?<id>SmithingSuite_\\w+)\\}(?<first>(?:[^\"\\\\]|\\\\.)*)\"(?<rest>(?:\\s*\\+\\s*\"(?:[^\"\\\\]|\\\\.)*\")*)",
            RegexOptions.Compiled);

        private static readonly Regex Piece = new Regex("\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.Compiled);
        private static readonly Regex ContinuedByIdentifier = new Regex("\\G\\s*\\+\\s*[A-Za-z_]", RegexOptions.Compiled);
        private static readonly Regex Placeholder =new Regex("\\{([A-Za-z_][A-Za-z0-9_]*)\\}", RegexOptions.Compiled);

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

        private static string[] Names(string text)
        {
            return Placeholder.Matches(text).Cast<Match>().Select(m => m.Groups[1].Value).Distinct().OrderBy(x => x).ToArray();
        }

        [Fact]
        public void EveryKeyedFallbackLiteralHasTheSamePlaceholdersAsItsXmlEntry()
        {
            var root = RepoRoot();
            var xml = XDocument.Load(Path.Combine(root, "src", "ModuleData", "Languages", "std_smithingsuite_strings.xml"));
            var xmlText = xml.Descendants("string")
                .Where(e => e.Attribute("id") != null && e.Attribute("text") != null)
                .ToDictionary(e => (string)e.Attribute("id"), e => (string)e.Attribute("text"));

            var checkedCount = 0;
            var mismatches = new List<string>();
            var sep = Path.DirectorySeparatorChar;
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(sep + "obj" + sep) && !f.Contains(sep + "bin" + sep)))
            {
                foreach (Match m in KeyedLiteral.Matches(File.ReadAllText(file)))
                {
                    string xmlValue;
                    if (!xmlText.TryGetValue(m.Groups["id"].Value, out xmlValue))
                    {
                        continue; // No XML entry yet: the literal itself is the text, nothing to compare.
                    }

                    var fallback = m.Groups["first"].Value
                        + string.Concat(Piece.Matches(m.Groups["rest"].Value).Cast<Match>().Select(p => p.Groups[1].Value));
                    var code = Names(fallback);
                    var xmlNames = Names(xmlValue);
                    checkedCount++;
                    if (!code.SequenceEqual(xmlNames))
                    {
                        mismatches.Add(m.Groups["id"].Value + ": code {" + string.Join(",", code)
                            + "} vs xml {" + string.Join(",", xmlNames) + "} in " + Path.GetFileName(file));
                    }
                }
            }

            Assert.True(checkedCount > 20, "Expected to compare many literals, compared " + checkedCount);
            Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
        }

        /// <summary>
        /// With the game language set to English the engine shows the in-code literal, not the XML
        /// entry (MBTextManager.GetLocalizedText), so both have to carry the same sentence.
        /// </summary>
        [Fact]
        public void EveryKeyedFallbackLiteralEqualsItsEnglishXmlText()
        {
            var root = RepoRoot();
            var english = LoadStrings(Path.Combine(root, "src", "ModuleData", "Languages", "std_smithingsuite_strings.xml"));

            var checkedCount = 0;
            var mismatches = new List<string>();
            var sep = Path.DirectorySeparatorChar;
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Contains(sep + "obj" + sep) && !f.Contains(sep + "bin" + sep)))
            {
                var source = File.ReadAllText(file);
                foreach (Match m in KeyedLiteral.Matches(source))
                {
                    string xmlValue;
                    if (!english.TryGetValue(m.Groups["id"].Value, out xmlValue))
                    {
                        continue;
                    }

                    // "{=Id}text" + SomeConstant: the sentence is completed elsewhere, nothing to compare here.
                    if (ContinuedByIdentifier.Match(source, m.Index + m.Length).Success)
                    {
                        continue;
                    }

                    var fallback = Regex.Unescape(m.Groups["first"].Value
                        + string.Concat(Piece.Matches(m.Groups["rest"].Value).Cast<Match>().Select(p => p.Groups[1].Value)));
                    checkedCount++;
                    if (!string.Equals(fallback, xmlValue, StringComparison.Ordinal))
                    {
                        mismatches.Add(m.Groups["id"].Value + " in " + Path.GetFileName(file)
                            + Environment.NewLine + "  code: " + fallback + Environment.NewLine + "  xml:  " + xmlValue);
                    }
                }
            }

            Assert.True(checkedCount > 20, "Expected to compare many literals, compared " + checkedCount);
            Assert.True(mismatches.Count == 0, string.Join(Environment.NewLine, mismatches));
        }

        private static Dictionary<string, string> LoadStrings(string path)
        {
            return XDocument.Load(path).Descendants("string")
                .Where(e => e.Attribute("id") != null && e.Attribute("text") != null)
                .ToDictionary(e => (string)e.Attribute("id"), e => (string)e.Attribute("text"));
        }

        [Theory]
        [InlineData("SmithingSuite_Advisor_Action")]
        [InlineData("SmithingSuite_Advisor_ActionOrder")]
        public void SearchTextsClaimTheBestFoundNotTheBest(string key) // B3
        {
            var languages = Path.Combine(RepoRoot(), "src", "ModuleData", "Languages");

            Assert.Contains("best design found", LoadStrings(Path.Combine(languages, "std_smithingsuite_strings.xml"))[key].ToLowerInvariant());
            Assert.Contains("gefunden", LoadStrings(Path.Combine(languages, "DE", "std_smithingsuite_strings_de.xml"))[key]);
        }

        [Theory]
        [InlineData("SmithingSuite_Advisor_ActionOrder")]
        [InlineData("SmithingSuite_Advisor_NoOrderMatch")]
        public void OrderTextsSayTheCheckIgnoresTheQualityModifier(string key) // B2
        {
            var languages = Path.Combine(RepoRoot(), "src", "ModuleData", "Languages");

            Assert.Contains("checked without a quality modifier", LoadStrings(Path.Combine(languages, "std_smithingsuite_strings.xml"))[key].ToLowerInvariant());
            Assert.Contains("ohne qualit", LoadStrings(Path.Combine(languages, "DE", "std_smithingsuite_strings_de.xml"))[key].ToLowerInvariant());
        }

        [Fact]
        public void TheNothingFoundTextDoesNotClaimTheSearchStayedWithinSkill() // B4
        {
            var languages = Path.Combine(RepoRoot(), "src", "ModuleData", "Languages");
            const string key = "SmithingSuite_Advisor_NoImprovement";

            Assert.DoesNotContain("skill", LoadStrings(Path.Combine(languages, "std_smithingsuite_strings.xml"))[key]);
            Assert.DoesNotContain("fertigkeit", LoadStrings(Path.Combine(languages, "DE", "std_smithingsuite_strings_de.xml"))[key].ToLowerInvariant());
        }

        [Fact]
        public void AdvisorMessagesFitOnOneChatLine()
        {
            var languages = Path.Combine(RepoRoot(), "src", "ModuleData", "Languages");
            foreach (var file in new[] { Path.Combine(languages, "std_smithingsuite_strings.xml"), Path.Combine(languages, "DE", "std_smithingsuite_strings_de.xml") })
            {
                var strings = LoadStrings(file);
                var messages = strings.Where(s => s.Key.StartsWith("SmithingSuite_Advisor_Msg_", StringComparison.Ordinal)).ToList();
                Assert.Equal(7, messages.Count);
                // The "no better design" message is only ever shown with one of its reasons filled in.
                var reasons = strings.Where(s => s.Key.StartsWith("SmithingSuite_Advisor_Reason_", StringComparison.Ordinal)).ToList();
                Assert.Equal(4, reasons.Count);
                var noBetter = strings["SmithingSuite_Advisor_Msg_NoBetter"];
                var composed = reasons.Select(r => new KeyValuePair<string, string>(r.Key, noBetter.Replace("{REASON}", r.Value)));
                foreach (var message in messages.Where(s => s.Key != "SmithingSuite_Advisor_Msg_NoBetter").Concat(composed))
                {
                    // Longest values: a three-digit skill, a long usage name.
                    var shown = message.Value.Replace("{DIFFICULTY}", "300").Replace("{SKILL}", "300").Replace("{USAGE}", new string('x', 25));
                    Assert.DoesNotContain("\n", shown);
                    Assert.DoesNotContain("{", shown);
                    Assert.True(shown.Length <= 90, message.Key + " has " + shown.Length + " characters");
                }
            }
        }

        [Fact]
        public void EveryAdvisorStringIsUsed()
        {
            var root = RepoRoot();
            var used = string.Concat(Directory.EnumerateFiles(Path.Combine(root, "src", "UI"), "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText));
            var unused = LoadStrings(Path.Combine(root, "src", "ModuleData", "Languages", "std_smithingsuite_strings.xml")).Keys
                .Where(k => k.StartsWith("SmithingSuite_Advisor_", StringComparison.Ordinal) && !used.Contains("{=" + k + "}"));

            Assert.Empty(unused);
        }

        [Fact]
        public void GermanFileCoversEveryEnglishKeyWithTheSamePlaceholders()
        {
            var languages = Path.Combine(RepoRoot(), "src", "ModuleData", "Languages");
            var english = LoadStrings(Path.Combine(languages, "std_smithingsuite_strings.xml"));
            var german = LoadStrings(Path.Combine(languages, "DE", "std_smithingsuite_strings_de.xml"));

            var englishKeys = english.Keys.ToList();
            Assert.True(englishKeys.Count > 100, "Expected every English key, found " + englishKeys.Count);

            var problems = new List<string>();
            foreach (var key in englishKeys)
            {
                string de;
                if (!german.TryGetValue(key, out de) || string.IsNullOrWhiteSpace(de))
                {
                    problems.Add("missing in German: " + key);
                }
                else if (!Names(english[key]).SequenceEqual(Names(de)))
                {
                    problems.Add(key + ": en {" + string.Join(",", Names(english[key])) + "} vs de {" + string.Join(",", Names(de)) + "}");
                }
            }

            problems.AddRange(german.Keys.Where(k => !english.ContainsKey(k)).Select(k => "German key without English entry: " + k));
            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        }
    }
}
