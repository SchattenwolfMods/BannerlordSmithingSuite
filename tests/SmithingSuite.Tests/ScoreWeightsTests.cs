using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>B8: with every weight at 0 there is nothing to rank by, so no search runs.</summary>
    public class ScoreWeightsTests
    {
        [Fact]
        public void AllZero_IsTrueOnlyWhenNoWeightCounts()
        {
            Assert.True(new ScoreWeights(0f, 0f, 0f, 0f).AllZero);
            Assert.False(new ScoreWeights(0.1f, 0f, 0f, 0f).AllZero);
            Assert.False(new ScoreWeights(0f, 0.1f, 0f, 0f).AllZero);
            Assert.False(new ScoreWeights(0f, 0f, 0.1f, 0f).AllZero);
            Assert.False(new ScoreWeights(0f, 0f, 0f, 0.1f).AllZero);
        }
    }
}
