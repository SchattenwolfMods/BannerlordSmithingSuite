using System.Collections.Generic;
using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>U3: Shift/Ctrl and held Enter keep a weapon unticked in the overview, like the automation does.</summary>
    public sealed class BulkLeftOutTests
    {
        [Theory]
        [InlineData(false, "other", false)]
        [InlineData(true, "other", true)]
        [InlineData(false, "swordfine", true)]
        [InlineData(true, "swordfine", true)]
        public void AStackIsKeptWhenLockedOrUnticked(bool locked, string unticked, bool expected)
        {
            var leftOut = new HashSet<string> { unticked };

            Assert.Equal(expected, BulkSmeltSelection.IsKeptByPlayer(locked, "swordfine", leftOut));
        }
    }
}
