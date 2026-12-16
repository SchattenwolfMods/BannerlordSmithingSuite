using SmithingSuite.Logic;
using Xunit;

namespace SmithingSuite.Tests
{
    public class LogMarkersTests
    {
        [Fact]
        public void FormatError_carries_the_error_tag_and_message()
        {
            string line = LogMarkers.FormatError("12:34:56.789", "boom");

            Assert.Equal("[12:34:56.789] [ERROR] boom", line);
            Assert.Contains(LogMarkers.ErrorTag, line);
        }

        [Theory]
        [InlineData(true, false, true, "[08:00:00.000] SmithingSuite 1.0.0 commit=abc1234 proof=on verbose=off UIExtenderEx=ok")]
        [InlineData(false, true, false, "[08:00:00.000] SmithingSuite 1.0.0 commit=abc1234 proof=off verbose=on UIExtenderEx=failed")]
        public void FormatSessionStart_names_version_commit_logging_levels_and_ui_bridge(bool proof, bool verbose, bool uiOk, string expected)
        {
            Assert.Equal(expected, LogMarkers.FormatSessionStart("08:00:00.000", "1.0.0", "abc1234", proof, verbose, uiOk));
        }

        [Fact]
        public void FormatSessionStart_without_settings_or_commit_says_unknown_and_carries_no_error_tag()
        {
            string line = LogMarkers.FormatSessionStart("08:00:00.000", "1.0.0", null, null, null, true);

            Assert.Contains("commit=unknown", line);
            Assert.Contains("proof=unknown", line);
            Assert.Contains("verbose=unknown", line);
            Assert.DoesNotContain(LogMarkers.ErrorTag, line);
        }

        [Theory]
        [InlineData("1.0.0+abc1234", "1.0.0", "abc1234")]
        [InlineData("1.0.0+unknown", "1.0.0", "unknown")]
        [InlineData("1.0.0", "1.0.0", "unknown")]
        [InlineData("1.0.0+", "1.0.0", "unknown")]
        [InlineData(null, "?", "unknown")]
        public void SplitInformationalVersion_separates_version_and_commit(string input, string version, string commit)
        {
            string actualVersion;
            string actualCommit;
            LogMarkers.SplitInformationalVersion(input, out actualVersion, out actualCommit);

            Assert.Equal(version, actualVersion);
            Assert.Equal(commit, actualCommit);
        }

        [Fact]
        public void ErrorTag_is_the_stable_marker_scripts_search_for()
        {
            Assert.Equal("[ERROR]", LogMarkers.ErrorTag);
        }
    }
}
