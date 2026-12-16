using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// UIExtenderEx registers a mixin method as a Gauntlet command on the host VM only when it carries
    /// [DataSourceMethod]; without it ViewModel.ExecuteCommand silently does nothing on a click (T-0627).
    /// Source-text guard, needs no game install: every prefab Command.*="Name" that names a public method
    /// of a BaseViewModelMixin class must have that attribute.
    ///
    /// Second rule (typos): in the fragment prefabs that bind to a mixin (<see cref="MixinFragments"/>) every Command.*="Name"
    /// except the vanilla hint pair must name a public method of some mixin or ViewModel class in src. Without it a misspelt
    /// command is not a mixin method at all, so the first rule skips it and the click stays dead without any error.
    /// </summary>
    public sealed class DataSourceMethodGuardTests
    {
        private static readonly Regex CommandBinding = new Regex(@"(Command\.\w+)\s*=\s*""(\w+)""", RegexOptions.Compiled);
        private static readonly Regex MixinClass = new Regex(@"class\s+(\w+)\s*:\s*BaseViewModelMixin<", RegexOptions.Compiled);
        private static readonly Regex ViewModelOrMixinClass = new Regex(@"class\s+(\w+)\s*:\s*(?:BaseViewModelMixin<|ViewModel\b)", RegexOptions.Compiled);

        // Prefabs that are fragments injected into a vanilla screen and bound to a mixin (the overview window has its own view model).
        private static readonly string[] MixinFragments = { "AdvisorTriggerButton.xml", "AdvisorPopup.xml", "SmithingSuiteOverviewButton.xml", "SmithingSuiteBulkHint.xml" };

        // Vanilla's hint pair, provided by the engine on the data source of every HintWidget; not a method of ours.
        private static readonly string[] HintCommands = { "ExecuteBeginHint", "ExecuteEndHint" };
        private static readonly Regex PublicMethod = new Regex(@"^\s*public\s+(?:override\s+|static\s+)*[\w<>\[\],.?]+\s+(\w+)\s*\(", RegexOptions.Compiled);

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI", "Prefabs")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return dir.FullName;
        }

        /// <summary>Mixin class name -> (method name -> has [DataSourceMethod]).</summary>
        private static Dictionary<string, Dictionary<string, bool>> MixinMethods(string root)
        {
            return ClassMethods(root, MixinClass);
        }

        private static Dictionary<string, Dictionary<string, bool>> ClassMethods(string root, Regex classPattern)
        {
            var result = new Dictionary<string, Dictionary<string, bool>>();
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
                {
                    continue;
                }

                var lines = File.ReadAllLines(file);
                for (var i = 0; i < lines.Length; i++)
                {
                    var cls = classPattern.Match(lines[i]);
                    if (!cls.Success)
                    {
                        continue;
                    }

                    var methods = new Dictionary<string, bool>();
                    result[cls.Groups[1].Value] = methods;

                    // Class body ends at the first line closing at the class's own indentation.
                    var indent = lines[i].Length - lines[i].TrimStart().Length;
                    var close = new string(' ', indent) + "}";
                    for (var j = i + 1; j < lines.Length && lines[j].TrimEnd() != close; j++)
                    {
                        var m = PublicMethod.Match(lines[j]);
                        if (!m.Success)
                        {
                            continue;
                        }

                        var annotated = false;
                        for (var k = j - 1; k > i; k--)
                        {
                            var t = lines[k].Trim();
                            if (t.StartsWith("[", StringComparison.Ordinal))
                            {
                                annotated |= Regex.IsMatch(t, @"\bDataSourceMethod\b");
                            }
                            else if (!t.StartsWith("//", StringComparison.Ordinal) && t.Length != 0)
                            {
                                break;
                            }
                        }

                        methods[m.Groups[1].Value] = annotated;
                    }
                }
            }

            return result;
        }

        [Fact]
        public void PatchedMainActionCommandNamesAnExistingDataSourceMethod()
        {
            // The prefab patch swaps the vanilla button's Command.Click to BulkActionMixin.MainActionCommand; a typo or a missing
            // [DataSourceMethod] would leave the main button dead (vanilla's own command is replaced).
            var root = RepoRoot();
            var mixin = File.ReadAllText(Path.Combine(root, "src", "UI", "BulkActionMixin.cs"));
            var constant = Regex.Match(mixin, @"MainActionCommand\s*=\s*""(\w+)""");
            Assert.True(constant.Success, "BulkActionMixin.MainActionCommand not found");

            var patch = File.ReadAllText(Path.Combine(root, "src", "UI", "AdvisorPrefabExtensions.cs"));
            Assert.Matches(@"new Attribute\(""Command\.Click"",\s*BulkActionMixin\.MainActionCommand\)", patch);

            var methods = MixinMethods(root);
            bool annotated;
            Assert.True(methods["BulkActionMixin"].TryGetValue(constant.Groups[1].Value, out annotated), "no public method " + constant.Groups[1].Value);
            Assert.True(annotated, constant.Groups[1].Value + " lacks [DataSourceMethod]");
        }

        [Fact]
        public void EveryPrefabCommandBoundToAMixinMethodCarriesDataSourceMethod()
        {
            var root = RepoRoot();
            var mixins = MixinMethods(root);
            Assert.NotEmpty(mixins);

            var failures = new List<string>();
            var checkedCount = 0;
            foreach (var xml in Directory.EnumerateFiles(Path.Combine(root, "src", "UI", "Prefabs"), "*.xml"))
            {
                var names = CommandBinding.Matches(File.ReadAllText(xml)).Cast<Match>()
                    .Select(m => m.Groups[2].Value).Distinct();
                foreach (var name in names)
                {
                    foreach (var mixin in mixins)
                    {
                        bool annotated;
                        if (!mixin.Value.TryGetValue(name, out annotated))
                        {
                            continue;
                        }

                        checkedCount++;
                        if (!annotated)
                        {
                            failures.Add(Path.GetFileName(xml) + ": " + EventsOf(xml, name) + "=\"" + name + "\" -> "
                                + mixin.Key + "." + name + " lacks [DataSourceMethod]");
                        }
                    }
                }
            }

            Assert.True(checkedCount > 0, "No prefab command bound to a mixin method was found: the guard checked nothing.");
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        }

        // The real binding name(s) for a method in a prefab, e.g. Command.Click.
        private static string EventsOf(string xml, string method)
        {
            return string.Join("/", CommandBinding.Matches(File.ReadAllText(xml)).Cast<Match>()
                .Where(m => m.Groups[2].Value == method).Select(m => m.Groups[1].Value).Distinct());
        }

        [Fact]
        public void EveryCommandInAMixinFragmentPrefabNamesAMethodThatExists()
        {
            var root = RepoRoot();
            var known = new HashSet<string>(ClassMethods(root, ViewModelOrMixinClass).SelectMany(c => c.Value.Keys));
            Assert.NotEmpty(known);

            var failures = new List<string>();
            var checkedCount = 0;
            foreach (var name in MixinFragments)
            {
                var xml = Path.Combine(root, "src", "UI", "Prefabs", name);
                Assert.True(File.Exists(xml), name + " not found: update MixinFragments");
                foreach (Match m in CommandBinding.Matches(File.ReadAllText(xml)))
                {
                    var method = m.Groups[2].Value;
                    if (HintCommands.Contains(method))
                    {
                        continue;
                    }

                    checkedCount++;
                    if (!known.Contains(method))
                    {
                        failures.Add(name + ": " + m.Groups[1].Value + "=\"" + method + "\" names no public method of a mixin or ViewModel class in src");
                    }
                }
            }

            Assert.True(checkedCount > 0, "No command was checked: the guard checked nothing.");
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        }
    }
}
