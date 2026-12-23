using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// "Refine missing" only protects the charcoal reserve. With a Hardwood or Ore reserve set, its tooltip has to say
    /// that these two do not apply. Source-text guard: the UI layer is not compiled here.
    /// </summary>
    public sealed class DesignMissingReserveHintGuardTests
    {
        [Fact]
        public void TheHintSaysThatHardwoodAndOreReservesAreIgnored()
        {
            Assert.Matches(
                new Regex(@"if \(SmithingSuiteConfig\.HardwoodReserve > 0 \|\| SmithingSuiteConfig\.OreReserve > 0\)\s*\{\s*hint \+= "" "" \+ Localized\(""\{=SmithingSuite_DesignMissing_HintIgnored\}"),
                Source());
        }

        [Fact]
        public void BothReservesArePartOfTheCacheKey()
        {
            Assert.Matches(
                new Regex(@"key\.Append\('\|'\)\.Append\(SmithingSuiteConfig\.HardwoodReserve\)\.Append\('\|'\)\.Append\(SmithingSuiteConfig\.OreReserve\);"),
                Source());
        }

        private static string Source()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, "src", "UI", "DesignMissingMixin.cs"));
        }
    }
}
