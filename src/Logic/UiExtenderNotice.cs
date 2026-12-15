namespace SmithingSuite.Logic
{
    /// <summary>
    /// The notice for a missing UIExtenderEx (SPEC-SLICE10 R-C3): one sentence, written to the log at
    /// registration and shown once per campaign load as a chat line. Selection is pure so the
    /// once-only rule is unit-tested; the game text is localised by the caller under the same id.
    /// </summary>
    public static class UiExtenderNotice
    {
        public const string Sentence =
            "UIExtenderEx unavailable - the crafting advisor and the Smithy overview window are off; "
            + "'Smelt and refine automatically' in the town menu still works.";

        /// <summary>The sentence to show now, or null when nothing is to be shown.</summary>
        public static string Select(bool registrationFailed, bool alreadyShown)
        {
            return registrationFailed && !alreadyShown ? Sentence : null;
        }
    }
}
