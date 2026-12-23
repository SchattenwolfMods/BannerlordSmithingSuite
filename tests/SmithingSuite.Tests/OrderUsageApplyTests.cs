using System;
using System.IO;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// In order mode the search rates the order's usage, so setting the design has to select that one, not the usage
    /// the panel showed before. Source-text guard: the UI layer is not compiled here.
    /// </summary>
    public sealed class OrderUsageApplyTests
    {
        [Fact]
        public void SearchAndApplyUseTheOrderUsage()
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            string source = File.ReadAllText(Path.Combine(dir.FullName, "src", "UI", "WeaponDesignAdvisorMixin.cs"));

            Assert.Contains("string usageId = order == null ? live.UsageId : order.GetStatWeapon()?.WeaponDescriptionId;", source);
            Assert.Contains("SetDesign(vm, crafting, decision, ActiveOrder(vm)?.GetStatWeapon()?.WeaponDescriptionId ?? SelectedUsageId(crafting))", source);
            // The success path as a sequence: the catch path selects the usage too and must not satisfy this.
            Assert.Matches(@"vm\.RefreshItem\(\);\s*SelectUsage\(vm, crafting, usageId\);\s*crafting\.UpdateHistory\(\);", source);
        }
    }
}
