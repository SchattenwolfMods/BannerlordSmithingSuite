using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// TextObject keeps the tokens of its first rendering: a new Value alone never shows until CacheTokens() is
    /// called, so the wait menu kept saying "off" after smelting had been switched on. Source-text guard: the
    /// Integration layer is not compiled here.
    /// </summary>
    public sealed class WaitMenuLabelRefreshGuardTests
    {
        [Fact]
        public void EveryNewMenuLabelValueIsFollowedByCacheTokens()
        {
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Integration", "WaitMenuEntries.cs"));

            int assigned = Regex.Matches(source, @"args\.Text\.Value\s*=(?!=)").Count;
            int refreshed = Regex.Matches(source, @"args\.Text\.Value\s*=(?!=)[^;]*;\s*args\.Text\.CacheTokens\(\);").Count;

            Assert.True(assigned > 0, "The wait menu entries no longer set their label through args.Text.Value.");
            Assert.True(assigned == refreshed, "Call args.Text.CacheTokens() right after setting args.Text.Value.");
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Integration")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return dir.FullName;
        }
    }
}
