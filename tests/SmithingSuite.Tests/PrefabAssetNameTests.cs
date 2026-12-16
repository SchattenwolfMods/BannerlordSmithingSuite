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
    /// Skips (never passes) when no Bannerlord install is found: xUnit v2 has no dynamic skip.
    /// Game path: env BANNERLORD_PATH, else the fixed Steam paths of src/Directory.Build.props.
    /// </summary>
    public sealed class GameInstallFactAttribute : FactAttribute
    {
        public GameInstallFactAttribute()
        {
            if (GameAssets.GamePath() == null)
            {
                Skip = "No Bannerlord install found (set BANNERLORD_PATH).";
            }
        }
    }

    internal static class GameAssets
    {
        // Only the TaleWorlds modules this mod depends on (src/SubModule.xml DependedModules): an asset from a module the player
        // may not have loaded draws nothing, silently. Our own module and third-party mods are no valid source either.
        private static readonly string[] KnownTaleWorldsModules =
        {
            "Native", "SandBox", "SandBoxCore", "StoryMode", "CustomBattle", "Multiplayer", "BirthAndDeath", "NavalDLC"
        };

        private static string[] DependedOfficialModules()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "src", "SubModule.xml")))
            {
                dir = dir.Parent;
            }

            if (dir == null)
            {
                throw new InvalidOperationException("src/SubModule.xml not found above " + AppContext.BaseDirectory);
            }

            var depended = XDocument.Load(Path.Combine(dir.FullName, "src", "SubModule.xml")).Descendants("DependedModule")
                .Select(e => (string)e.Attribute("Id")).Where(id => id != null);
            return KnownTaleWorldsModules
                .Where(known => depended.Any(id => string.Equals(id, known, StringComparison.OrdinalIgnoreCase))).ToArray();
        }

        private const string Suffix = @"\SteamLibrary\steamapps\common\Mount & Blade II Bannerlord";

        public static string GamePath()
        {
            var env = Environment.GetEnvironmentVariable("BANNERLORD_PATH");
            if (!string.IsNullOrEmpty(env) && Directory.Exists(Path.Combine(env, "Modules")))
            {
                return env;
            }

            foreach (var drive in new[] { "C:", "D:", "E:", "F:" })
            {
                var path = drive + Suffix;
                if (Directory.Exists(Path.Combine(path, "Modules")))
                {
                    return path;
                }
            }

            return null;
        }

        private static IEnumerable<string> ModuleGuiDirs()
        {
            var modules = Path.Combine(GamePath(), "Modules");
            return DependedOfficialModules().Select(m => Path.Combine(modules, m, "GUI")).Where(Directory.Exists);
        }

        public static HashSet<string> SpriteNames()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var gui in ModuleGuiDirs())
            {
                foreach (var file in Directory.EnumerateFiles(gui, "*SpriteData.xml"))
                {
                    var doc = XDocument.Load(file);

                    // Raw atlas parts, plus the named sprites (GenericSprite, NineRegionSprite, ...) under <Sprites>.
                    var declared = doc.Descendants("SpritePart").Elements("Name")
                        .Concat(doc.Descendants("Sprites").Elements().Elements("Name"));
                    foreach (var n in declared)
                    {
                        names.Add(n.Value.Trim());
                    }
                }
            }

            return names;
        }

        public static HashSet<string> BrushNames()
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var gui in ModuleGuiDirs())
            {
                var dir = Path.Combine(gui, "Brushes");
                if (!Directory.Exists(dir))
                {
                    continue;
                }

                foreach (var file in Directory.EnumerateFiles(dir, "*.xml"))
                {
                    foreach (var b in XDocument.Load(file).Descendants("Brush"))
                    {
                        var name = (string)b.Attribute("Name");
                        if (!string.IsNullOrEmpty(name))
                        {
                            names.Add(name);
                        }
                    }
                }
            }

            return names;
        }
    }

    /// <summary>
    /// Gauntlet draws nothing, silently, for an unknown sprite or brush name (CompanionSuite's
    /// "BlankWhiteSquare9" bug). Every Sprite="..." / Brush="..." in a prefab must be declared in the
    /// official game modules' GUI data.
    /// </summary>
    public class PrefabAssetNameTests
    {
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

        private static void AssertAllKnown(string attribute, HashSet<string> known)
        {
            var files = Directory.EnumerateFiles(PrefabDirectory(), "*.xml").ToList();
            Assert.NotEmpty(files);
            Assert.NotEmpty(known);

            var pattern = new Regex("(?<![\\w.])" + attribute + "=\"([^\"]*)\"");
            var checkedCount = 0;
            var unknown = new List<string>();
            foreach (var file in files)
            {
                foreach (Match m in pattern.Matches(File.ReadAllText(file)))
                {
                    var value = m.Groups[1].Value.Trim();
                    if (value.Length == 0 || value.StartsWith("@", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    checkedCount++;
                    if (!known.Contains(value))
                    {
                        unknown.Add(Path.GetFileName(file) + ": " + attribute + "=\"" + value + "\" not found");
                    }
                }
            }

            Assert.True(checkedCount > 0, "No " + attribute + " value was checked (silent no-op).");
            Assert.True(unknown.Count == 0, string.Join(Environment.NewLine, unknown));
        }

        [GameInstallFact]
        public void EverySpriteNameInAPrefabIsDeclaredInTheGameFiles()
        {
            AssertAllKnown("Sprite", GameAssets.SpriteNames());
        }

        [GameInstallFact]
        public void EveryBrushNameInAPrefabIsDeclaredInTheGameFiles()
        {
            AssertAllKnown("Brush", GameAssets.BrushNames());
        }
    }
}
