using System;
using System.IO;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// The crafting screen writes its weapon locks to the saved list only when the screen closes
    /// (CraftingVM.ExecuteCancel), while the planner reads that saved list. Opening the overview from
    /// the crafting screen therefore has to save the locks first, or a weapon locked a moment ago can
    /// be smelted. Source-text guard: the UI layer is not compiled here.
    /// </summary>
    public sealed class CraftingScreenLockGuardTests
    {
        [Fact]
        public void TheOverviewIsOpenedOnlyAfterTheScreenLocksAreSaved()
        {
            string source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "UI", "CraftingOverviewMixin.cs"));

            int open = source.IndexOf("behavior.OpenOverview(", StringComparison.Ordinal);
            Assert.True(open >= 0, "The crafting screen no longer opens the overview through behavior.OpenOverview.");

            int save = source.IndexOf("Smelting.SaveItemLockStates()", StringComparison.Ordinal);
            Assert.True(save >= 0 && save < open,
                "Save the crafting screen's lock states (Smelting.SaveItemLockStates) before OpenOverview.");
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
