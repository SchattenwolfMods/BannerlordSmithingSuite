using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    /// <summary>B7: every distinct failure reaches the log once.</summary>
    public class SeenMessagesTests
    {
        [Fact]
        public void FirstTime_IsTrueOncePerDistinctMessage()
        {
            var seen = new SeenMessages();

            Assert.True(seen.FirstTime("first"));
            Assert.False(seen.FirstTime("first"));
            Assert.True(seen.FirstTime("second"));
            Assert.False(seen.FirstTime("second"));
        }
    }
}
