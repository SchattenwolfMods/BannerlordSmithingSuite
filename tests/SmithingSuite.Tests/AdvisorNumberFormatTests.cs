using System.Globalization;
using SmithingSuite.Advisor;
using Xunit;

namespace SmithingSuite.Tests
{
    public sealed class AdvisorNumberFormatTests
    {
        private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");
        private static readonly CultureInfo De = CultureInfo.GetCultureInfo("de-DE");

        [Theory]
        [InlineData(94.0f, "94")]
        [InlineData(101.0f, "101")]
        [InlineData(10.1f, "10.1")]
        [InlineData(10.04f, "10")]
        [InlineData(0f, "0")]
        [InlineData(9.96f, "10")]
        [InlineData(-94.0f, "-94")]
        [InlineData(-10.1f, "-10.1")]
        [InlineData(-0.04f, "0")]
        public void StatDropsTrailingZeroEnglish(float value, string expected)
        {
            Assert.Equal(expected, AdvisorNumberFormat.Stat(value, En));
        }

        [Fact]
        public void StatUsesGermanDecimalComma()
        {
            Assert.Equal("10,1", AdvisorNumberFormat.Stat(10.1f, De));
            Assert.Equal("94", AdvisorNumberFormat.Stat(94.0f, De));
        }

        [Fact]
        public void GoldIsWholeWithThousandsSeparator()
        {
            Assert.Equal("625", AdvisorNumberFormat.Gold(625.0f, En));
            Assert.Equal("1,250", AdvisorNumberFormat.Gold(1250f, En));
            Assert.Equal("1.250", AdvisorNumberFormat.Gold(1250f, De));
            Assert.Equal("637", AdvisorNumberFormat.Gold(636.6f, En));
            Assert.Equal("626", AdvisorNumberFormat.Gold(625.5f, En));
            Assert.Equal("-626", AdvisorNumberFormat.Gold(-625.5f, En));
            Assert.Equal("-1,250", AdvisorNumberFormat.Gold(-1250f, En));
            Assert.Equal("0", AdvisorNumberFormat.Gold(-0.4f, En));
            Assert.Equal("123.456", AdvisorNumberFormat.Gold(123456f, De));
        }
    }
}
