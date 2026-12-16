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
        /// The session header, written at every campaign start regardless of the logging switches, so any log
        /// shows which build ran and how it logs:
        /// "[HH:mm:ss.fff] SmithingSuite 1.0.0 commit=abc1234 proof=on verbose=off UIExtenderEx=ok".
        /// A null <paramref name="proof"/> / <paramref name="verbose"/> (MCM not available) reads "unknown".
        /// </summary>
        public static string FormatSessionStart(string timestamp, string version, string commit, bool? proof, bool? verbose, bool uiExtenderOk)
        {
            return "[" + timestamp + "] SmithingSuite " + version + " commit=" + (string.IsNullOrEmpty(commit) ? "unknown" : commit)
                + " proof=" + OnOffOrUnknown(proof) + " verbose=" + OnOffOrUnknown(verbose)
                + " UIExtenderEx=" + (uiExtenderOk ? "ok" : "failed");
        }

        /// <summary>
        /// Splits an AssemblyInformationalVersion "1.0.0+abc1234" into version "1.0.0" and commit "abc1234";
        /// without a "+" (or with nothing after it) the commit is "unknown".
        /// </summary>
        public static void SplitInformationalVersion(string informationalVersion, out string version, out string commit)
        {
            string text = informationalVersion ?? string.Empty;
            int plus = text.IndexOf('+');
            version = plus < 0 ? text : text.Substring(0, plus);
            commit = plus < 0 ? string.Empty : text.Substring(plus + 1);
            if (version.Length == 0)
            {
                version = "?";
            }

            if (commit.Length == 0)
            {
                commit = "unknown";
            }
        }

        private static string OnOffOrUnknown(bool? value)
        {
            return value.HasValue ? (value.Value ? "on" : "off") : "unknown";
        }
    }
}
