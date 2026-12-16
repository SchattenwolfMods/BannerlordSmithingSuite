namespace SmithingSuite.Logic
{
    /// <summary>
    /// The caller-supplied settings for one <see cref="SmithingRun.Execute"/> call. Exists because
    /// this engine-free layer cannot reference <c>SmithingSuiteConfig</c>/MCM: the caller reads
    /// the config and hands the values in. One object instead of a growing parameter list, so a
    /// further setting does not change the <c>Execute</c> signature again.
    /// </summary>
    public sealed class SmithingRunOptions
    {
        /// <summary>
        /// Percentage of each smith's stamina the first SMELT phase may plan against (charcoal
        /// refines for those smelts included). Clamped to 0..100 by
        /// <see cref="SmithSnapshot.ForSmeltShare"/>, so a bad value cannot over-spend. 0 turns
        /// smelting off entirely: the REST SMELT phase only runs when this is above 0.
        /// </summary>
        public int SmeltSharePercent { get; }

        /// <summary>Guard rules for both smelt phases. Never null.</summary>
        public SmeltGuardRules GuardRules { get; }

        /// <summary>
        /// Refine goal, per-tier target and charcoal reserve (SPEC-SLICE15). Never null; defaults to
        /// <see cref="RefinePolicy.HighestTier"/>, the behaviour before Slice 15.
        /// </summary>
        public RefinePolicy Refine { get; }

        public SmithingRunOptions(int smeltSharePercent, SmeltGuardRules guardRules, RefinePolicy refine = null)
        {
            SmeltSharePercent = smeltSharePercent;
            GuardRules = guardRules ?? SmeltGuardRules.Default;
            Refine = refine ?? RefinePolicy.HighestTier;
        }
    }
}
