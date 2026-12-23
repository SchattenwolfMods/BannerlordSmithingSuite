using System;
using System.IO;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// Source-text guards for the parts of the smelt protection that live in the UI and Integration layers, which are
    /// not compiled here.
    /// </summary>
    public sealed class SmeltProtectionGuardTests
    {
        [Fact]
        public void TheConnectorReadsTheNotMerchandiseFlagOfTheItem()
        {
            Assert.Contains("item.NotMerchandise", Source("Integration", "SmithingConnector.cs"));
        }

        [Fact]
        public void BulkStacksKeepWhatIsUntickedInTheOverview()
        {
            Assert.Contains("BulkSmeltSelection.IsKeptByPlayer(item.IsLocked, key, SmithingSession.ExcludedStacks)",
                Source("UI", "BulkActionMixin.cs"));
        }

        [Fact]
        public void TheOverviewNamesEveryBlockReason()
        {
            string source = Source("UI", "Overview", "OverviewTextRenderer.cs");

            foreach (string reason in Enum.GetNames(typeof(SmeltBlockReason)))
            {
                if (reason != nameof(SmeltBlockReason.None))
                {
                    Assert.Contains("case \"" + reason + "\":", source);
                }
            }
        }

        private static string Source(params string[] parts)
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !Directory.Exists(Path.Combine(dir.FullName, "src", "UI")))
            {
                dir = dir.Parent;
            }

            Assert.NotNull(dir);
            return File.ReadAllText(Path.Combine(dir.FullName, "src", Path.Combine(parts)));
        }
    }
}
