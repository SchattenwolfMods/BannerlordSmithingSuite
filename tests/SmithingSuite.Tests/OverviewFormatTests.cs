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
        public void AdjacentIdenticalActionsFoldIntoOneRow()
        {
            var groups = OverviewFormat.Group(new[] { Smelt("Sword"), Smelt("Sword"), Smelt("Axe"), Smelt("Axe"), Smelt("Axe") });

            Assert.Equal(new[] { 2, 3 }, groups.Select(g => g.Count).ToArray());
            Assert.Equal(new[] { "Sword", "Axe" }, groups.Select(g => g.Action.Target).ToArray());
        }

        [Fact]
        public void NonAdjacentIdenticalActionsFoldInOrderOfFirstOccurrence()
        {
            var groups = OverviewFormat.Group(new[]
            {
                Smelt("Sword"),
                Smelt("Axe"),
                Smelt("Sword"),
                Smelt("Mace"),
                Smelt("Axe"),
                Smelt("Sword")
            });

            Assert.Equal(new[] { "Sword", "Axe", "Mace" }, groups.Select(g => g.Action.Target).ToArray());
            Assert.Equal(new[] { 3, 2, 1 }, groups.Select(g => g.Count).ToArray());
        }

        [Fact]
        public void DifferingQualityOrPhaseStaySeparate_ADifferingReasonAloneFolds()
        {
            // The reason is no longer shown, so rows that differ only in it would look like duplicates.
            var groups = OverviewFormat.Group(new[]
            {
                Smelt("Sword"),
                Smelt("Sword", reason: "CuriousSmelterPreferred"),
                Smelt("Sword", quality: ItemQualityLevel.Fine),
                Smelt("Sword", quality: ItemQualityLevel.Fine, phase: OverviewPhase.RestSmelt)
            });

            Assert.Equal(new[] { 2, 1, 1 }, groups.Select(g => g.Count).ToArray());
        }

        [Fact]
        public void TheCharcoalPreparationStaysSeparateFromTheSameRefine()
        {
            var formula = new RefineFormulaSnapshot(1, 0, 1, 0, 0, 1, 1, 0, 0);
            OverviewAction R(string reason) => new OverviewAction(OverviewPhase.RestSmelt, "h1", "Refine", "", formula, reason, 5);

            var groups = OverviewFormat.Group(new[] { R(OverviewPresentation.CharcoalForSmeltingKey), R("OnlyCandidate") });

            Assert.Equal(2, groups.Count);
        }

        [Fact]
        public void RowsOfDifferentStacksAreNeverMerged()
        {
            OverviewAction Stack(string key) => new OverviewAction(OverviewPhase.Smelt, "h1", "Smelt", "Sword", null, "PracticalSmelterPreferred", 10, ItemQualityLevel.Common, key);

            var groups = OverviewFormat.Group(new[] { Stack("sword"), Stack("sword:sturdy"), Stack("sword"), Stack("sword:sturdy") });

            Assert.Equal(new[] { "sword", "sword:sturdy" }, groups.Select(g => g.Action.StackKey).ToArray());
            Assert.Equal(new[] { 2, 2 }, groups.Select(g => g.Count).ToArray());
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
