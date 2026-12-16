namespace SmithingSuite.Logic
{
    /// <summary>
    /// Engine-free formatting of error lines in the mod log. Error lines are written regardless of
    /// VerboseLogging and always carry <see cref="ErrorTag"/>, so a script or an in-game health
    /// check can detect failures by searching for that one tag (see HealthScenario).
    /// </summary>
    public static class LogMarkers
    {
        public const string ErrorTag = "[ERROR]";

        /// <summary>"[HH:mm:ss.fff] [ERROR] message" - same timestamp prefix as an ordinary line.</summary>
        public static string FormatError(string timestamp, string message)
        {
            return "[" + timestamp + "] " + ErrorTag + " " + message;
        }

        /// <summary>
        /// The one line written at every campaign start regardless of VerboseLogging, so any log shows which build ran
        /// and with which logging level: "[HH:mm:ss.fff] SmithingSuite 1.0.0 loaded, verbose=off, UIExtenderEx=ok".
        /// </summary>
        public static string FormatSessionStart(string timestamp, string version, bool? verbose, bool uiExtenderOk)
        {
            string verboseText = verbose.HasValue ? (verbose.Value ? "on" : "off") : "unknown";
            return "[" + timestamp + "] SmithingSuite " + version + " loaded, verbose=" + verboseText + ", UIExtenderEx=" + (uiExtenderOk ? "ok" : "failed");
        }
    }
}
