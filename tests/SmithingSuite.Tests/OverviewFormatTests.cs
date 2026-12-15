using System.Linq;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    public class OverviewFormatTests
    {
        [Theory]
        [InlineData(12, "+12")]
        [InlineData(-3, "-3")]
        [InlineData(0, "0")]
        public void SignedDeltaPrintsASignExceptForZero(int delta, string text)
        {
            Assert.Equal(text, OverviewFormat.SignedDelta(delta));
        }

        private static OverviewAction Smelt(string target, string reason = "PracticalSmelterPreferred", OverviewPhase phase = OverviewPhase.Smelt,
            ItemQualityLevel quality = ItemQualityLevel.Common)
        {
            return new OverviewAction(phase, "h1", "Smelt", target, null, reason, 10, quality);
        }

        [Fact]
        public void AdjacentIdenticalActionsFoldIntoOneRowWithSummedCost()
        {
            var groups = OverviewFormat.Group(new[] { Smelt("Sword"), Smelt("Sword"), Smelt("Axe"), Smelt("Axe"), Smelt("Axe") });

            Assert.Equal(new[] { 2, 3 }, groups.Select(g => g.Count).ToArray());
            Assert.Equal(new[] { 20, 30 }, groups.Select(g => g.TotalStaminaCost).ToArray());
            Assert.Equal(new[] { "Sword", "Axe" }, groups.Select(g => g.Action.Target).ToArray());
        }

        [Fact]
        public void NonAdjacentOrDifferingActionsStaySeparate()
        {
            var groups = OverviewFormat.Group(new[]
            {
                Smelt("Sword"),
                Smelt("Axe"),
                Smelt("Sword"),
                Smelt("Sword", reason: "CuriousSmelterPreferred"),
                Smelt("Sword", reason: "CuriousSmelterPreferred", quality: ItemQualityLevel.Fine),
                Smelt("Sword", reason: "CuriousSmelterPreferred", quality: ItemQualityLevel.Fine, phase: OverviewPhase.RestSmelt)
            });

            Assert.Equal(6, groups.Count);
            Assert.All(groups, g => Assert.Equal(1, g.Count));
        }

        [Fact]
        public void RefinesFoldOnlyWhenTheFormulaMatches()
        {
            var f1 = new RefineFormulaSnapshot(1, 0, 1, 0, 0, 1, 1, 0, 0);
            var f2 = new RefineFormulaSnapshot(2, 0, 1, 0, 0, 1, 1, 0, 0);
            OverviewAction R(RefineFormulaSnapshot f) => new OverviewAction(OverviewPhase.Refine, "h1", "Refine", "", f, "OnlyCandidate", 5);

            var groups = OverviewFormat.Group(new[] { R(f1), R(f1), R(f2) });

            Assert.Equal(new[] { 2, 1 }, groups.Select(g => g.Count).ToArray());
        }

        [Fact]
        public void NoActionsGiveNoGroups()
        {
            Assert.Empty(OverviewFormat.Group(new OverviewAction[0]));
        }
    }
}
