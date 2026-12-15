using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// PRINZIPIEN section 1: prefab XML has no literal colours or brush overrides unless allowlisted with a
    /// reason. Each entry is (file, literal) -> (expected count, reason); a new literal, a changed count
    /// or a stale entry fails the test, so every colour in a prefab is a conscious decision.
    /// </summary>
    public class PrefabColourAllowlistTests
    {
        private static readonly Regex Literal = new Regex("((?:Font)?Color=\"#[0-9A-Fa-f]+\"|Brush\\.GlobalColor=\"[^\"]*\"|Brush\\.FontSize=\"[^\"]*\")", RegexOptions.Compiled);

        private static readonly Dictionary<string, KeyValuePair<int, string>> Allowed = new Dictionary<string, KeyValuePair<int, string>>
        {
            { "AdvisorPopup.xml|Color=\"#000000FF\"", Entry(1, "Scrim behind the popup (alpha 0.6): vanilla popups dim the screen with their own black scrim; there is no vanilla sprite for it.") },
            { "AdvisorPopup.xml|Brush.FontSize=\"20\"", Entry(1, "Pre-existing in the advisor popup, outside the overview slice; revisit with the advisor restyle (SPEC-SLICE8-UI D12).") },
            { "SmithingSuiteOverview.xml|Color=\"#000000FF\"", Entry(1, "Scrim behind the window (alpha 0.7): same vanilla black scrim as every vanilla popup.") },
            { "SmithingSuiteOverview.xml|Color=\"#5A4033FF\"", Entry(3, "Scrollbar track (alpha 0.5), copied from vanilla MultiSelectionQueryPopup.xml:90 - vanilla draws its track the same way.") },
            { "SmithingSuiteOverview.xml|FontColor=\"#61BF55FF\"", Entry(1, "Material gain in the overview table: the positive status colour of PRINZIPIEN section 6 (RundownTooltip.ExpectedChange.Text, state PositiveChange); a vanilla brush state cannot be selected from a prefab, so the exact value is set. The sign (+n) is always shown too.") },
            { "SmithingSuiteOverview.xml|FontColor=\"#F44242FF\"", Entry(1, "Material loss in the overview table: the negative status colour of PRINZIPIEN section 6 (Clan.Stat.Value.Text, state Warning); set as the exact value, the sign (-n) is always shown too.") }
        };

        private static KeyValuePair<int, string> Entry(int count, string reason)
        {
            return new KeyValuePair<int, string>(count, reason);
        }

        private static string PrefabDirectory()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI", "Prefabs")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return Path.Combine(dir.FullName, "src", "UI", "Prefabs");
        }

        [Fact]
        public void EveryLiteralColourInAPrefabIsAllowlistedWithItsCount()
        {
            var found = new Dictionary<string, int>();
            foreach (var file in Directory.EnumerateFiles(PrefabDirectory(), "*.xml"))
            {
                foreach (Match m in Literal.Matches(File.ReadAllText(file)))
                {
                    var key = Path.GetFileName(file) + "|" + m.Value;
                    int n;
                    found[key] = found.TryGetValue(key, out n) ? n + 1 : 1;
                }
            }

            var problems = new List<string>();
            foreach (var pair in found)
            {
                KeyValuePair<int, string> allowed;
                if (!Allowed.TryGetValue(pair.Key, out allowed))
                {
                    problems.Add("not allowlisted: " + pair.Key + " x" + pair.Value);
                }
                else if (allowed.Key != pair.Value)
                {
                    problems.Add(pair.Key + ": found " + pair.Value + ", allowlist says " + allowed.Key);
                }
            }

            problems.AddRange(Allowed.Keys.Where(k => !found.ContainsKey(k)).Select(k => "stale allowlist entry: " + k));
            Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        }
    }
}
