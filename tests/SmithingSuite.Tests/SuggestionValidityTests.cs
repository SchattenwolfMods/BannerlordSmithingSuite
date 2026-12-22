using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    public class SuggestionValidityTests
    {
        private static DesignFingerprint Design(string blade, int bladeScale = 100, int skill = 100, string template = "sword")
        {
            return new DesignFingerprint(template, skill, new SlotPiece(blade, 3, bladeScale), new SlotPiece("g", 3, 100),
                new SlotPiece("h", 3, 100), new SlotPiece("p", 3, 100));
        }

        private static readonly DesignCandidate Suggestion = Design("better").ToCandidate();

        [Theory]
        [InlineData("seed", 100, 100, "sword", SuggestionState.Applicable)]
        [InlineData("seed", 100, 250, "sword", SuggestionState.Applicable)]
        [InlineData("better", 100, 100, "sword", SuggestionState.Applied)]
        [InlineData("other", 100, 100, "sword", SuggestionState.Stale)]
        [InlineData("seed", 105, 100, "sword", SuggestionState.Stale)]
        [InlineData("better", 105, 100, "sword", SuggestionState.Stale)]
        [InlineData("seed", 100, 100, "axe", SuggestionState.Stale)]
        public void SuggestionSurvivesOnlyItsOwnDesigns(string blade, int scale, int skill, string template, SuggestionState expected)
        {
            Assert.Equal(expected, SuggestionValidity.Assess(Suggestion, Design("seed"), Design(blade, scale, skill, template)));
        }
    }
}
