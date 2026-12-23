using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// SmeltingVM.RefreshList builds a new list in roster order while the sort header still shows the chosen order.
    /// Vanilla re-applies it after every smelt; the refresh after an overview run has to do the same. Source-text
    /// guard: the UI layer is not compiled here.
    /// </summary>
    public sealed class SmeltListSortGuardTests
    {
        [Fact]
        public void TheRebuiltSmeltListIsSortedByTheChosenOrderAgain()
        {
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "UI", "CraftingOverviewMixin.cs"));

            Assert.Matches(new Regex(@"vm\.Smelting\.RefreshList\(\);\s*vm\.Smelting\.SortController\.SortByCurrentState\(\);"), source);
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return dir.FullName;
        }
    }
}
