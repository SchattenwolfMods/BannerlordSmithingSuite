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
    /// </summary>
    public sealed class DataSourceMethodGuardTests
    {
        private static readonly Regex CommandBinding = new Regex(@"Command\.\w+\s*=\s*""(\w+)""", RegexOptions.Compiled);
        private static readonly Regex MixinClass = new Regex(@"class\s+(\w+)\s*:\s*BaseViewModelMixin<", RegexOptions.Compiled);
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
                    var cls = MixinClass.Match(lines[i]);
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
                    .Select(m => m.Groups[1].Value).Distinct();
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
                            failures.Add(Path.GetFileName(xml) + ": Command.*=\"" + name + "\" -> "
                                + mixin.Key + "." + name + " lacks [DataSourceMethod]");
                        }
                    }
                }
            }

            Assert.True(checkedCount > 0, "No prefab command bound to a mixin method was found: the guard checked nothing.");
            Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
        }
    }
}
