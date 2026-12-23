using System;
using System.IO;
using System.Text.RegularExpressions;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>
    /// A bulk or hold run that ends early has to say why, and the smelt question must not promise more than the run can
    /// deliver (stamina or charcoal may run out first).
    /// </summary>
    public sealed class BulkStopMessageTests
    {
        [Theory]
        [InlineData(BulkStop.Cap, false)]
        [InlineData(BulkStop.Stamina, true)]
        [InlineData(BulkStop.Materials, true)]
        [InlineData(BulkStop.Reserve, true)]
        [InlineData(BulkStop.Items, false)]
        [InlineData(BulkStop.NoProgress, false)]
        [InlineData(BulkStop.Error, false)]
        [InlineData(BulkStop.Release, false)]
        [InlineData(BulkStop.Order, false)]
        [InlineData(BulkStop.Blocked, false)]
        [InlineData(BulkStop.ReserveWood, true)]
        [InlineData(BulkStop.ReserveOre, true)]
        public void TheStopsThePlayerCannotSeeComingAreToldToHim(BulkStop stop, bool told)
        {
            Assert.Equal(told, BulkRepeat.TellsThePlayer(stop));
        }

        // Source-text guards: the UI layer is not compiled here.

        [Fact]
        public void TheBulkRunShowsTheStopMessage()
        {
            Assert.Matches(
                new Regex(@"if \(BulkRepeat\.TellsThePlayer\(result\.Stop\)\)\s*\{\s*ShowStopMessage\(result\.Stop\);"),
                Source("BulkActionMixin.cs"));
        }

        [Fact]
        public void TheHoldRunShowsTheStopMessage()
        {
            Assert.Matches(
                new Regex(@"if \(run\.Stop\.HasValue && BulkRepeat\.TellsThePlayer\(run\.Stop\.Value\)\)\s*\{\s*BulkActionMixin\.ShowStopMessage\(run\.Stop\.Value\);"),
                Source("HoldEnterController.cs"));
        }

        [Theory]
        [InlineData("BulkActionMixin.cs")]
        [InlineData("HoldEnterController.cs")]
        public void TheSmeltQuestionNamesAnUpperBound(string file)
        {
            Assert.Contains("{=SmithingSuite_Bulk_SmeltAsk}Smelt up to {COUNT} ", Source(file));
        }

        [Fact]
        public void TheGermanSmeltQuestionNamesAnUpperBound()
        {
            string xml = File.ReadAllText(Path.Combine(RepoRoot(), "src", "ModuleData", "Languages", "DE", "std_smithingsuite_strings_de.xml"));

            Assert.Contains("\"SmithingSuite_Bulk_SmeltAsk\" text=\"Bis zu {COUNT} ", xml);
        }

        private static string Source(string file)
        {
            return File.ReadAllText(Path.Combine(RepoRoot(), "src", "UI", file));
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
