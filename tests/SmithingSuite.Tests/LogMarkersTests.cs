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
        [InlineData(false, true, "[08:00:00.000] SmithingSuite 1.0.0 loaded, verbose=off, UIExtenderEx=ok")]
        [InlineData(true, false, "[08:00:00.000] SmithingSuite 1.0.0 loaded, verbose=on, UIExtenderEx=failed")]
        public void FormatSessionStart_names_version_logging_level_and_ui_bridge(bool verbose, bool uiOk, string expected)
        {
            Assert.Equal(expected, LogMarkers.FormatSessionStart("08:00:00.000", "1.0.0", verbose, uiOk));
        }

        [Fact]
        public void FormatSessionStart_without_settings_says_unknown_and_carries_no_error_tag()
        {
            string line = LogMarkers.FormatSessionStart("08:00:00.000", "1.0.0", null, true);

            Assert.Contains("verbose=unknown", line);
            Assert.DoesNotContain(LogMarkers.ErrorTag, line);
        }

        [Fact]
        public void ErrorTag_is_the_stable_marker_scripts_search_for()
        {
            Assert.Equal("[ERROR]", LogMarkers.ErrorTag);
        }
    }
}
