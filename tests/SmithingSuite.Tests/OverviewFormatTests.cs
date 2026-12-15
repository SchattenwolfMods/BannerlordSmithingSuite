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
        public void NonAdjacentIdenticalActionsFoldInOrderOfFirstOccurrenceWithSummedCost()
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
            Assert.Equal(new[] { 30, 20, 10 }, groups.Select(g => g.TotalStaminaCost).ToArray());
        }

        [Fact]
        public void DifferingReasonQualityOrPhaseStaySeparate()
        {
            var groups = OverviewFormat.Group(new[]
            {
                Smelt("Sword"),
                Smelt("Sword", reason: "CuriousSmelterPreferred"),
                Smelt("Sword", reason: "CuriousSmelterPreferred", quality: ItemQualityLevel.Fine),
                Smelt("Sword", reason: "CuriousSmelterPreferred", quality: ItemQualityLevel.Fine, phase: OverviewPhase.RestSmelt)
            });

            Assert.Equal(4, groups.Count);
            Assert.All(groups, g => Assert.Equal(1, g.Count));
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
        public void AssignmentOnlyReasonsAreEveryRoutingReasonExceptThePerkOnes()
        {
            var routing = System.Enum.GetNames(typeof(RefineRoutingReason)).Concat(System.Enum.GetNames(typeof(SmeltRoutingReason)));
            foreach (string key in routing)
            {
                bool perk = key == "CuriousSmelterPreferred" || key == "PracticalSmelterPreferred";
                Assert.Equal(!perk, OverviewPresentation.IsAssignmentOnlyReason(key));
            }

            Assert.False(OverviewPresentation.IsAssignmentOnlyReason(OverviewPresentation.CharcoalForSmeltingKey));
        }

        [Fact]
        public void NoActionsGiveNoGroups()
        {
            Assert.Empty(OverviewFormat.Group(new OverviewAction[0]));
        }
    }
}
