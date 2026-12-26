namespace SmithingSuite.Logic
{
    /// <summary>How far a problem with a settings file holds automatic smithing back.</summary>
    public enum SettingsPause
    {
        None,
        Smelting,
        SmeltingAndRefining
    }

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

        /// <summary>What a problem with a settings file holds back; a paused smelt forces the share to 0.</summary>
        public SettingsPause Pause { get; }

        public SmithingRunOptions(int smeltSharePercent, SmeltGuardRules guardRules, RefinePolicy refine = null,
            SettingsPause pause = SettingsPause.None)
        {
            SmeltSharePercent = pause == SettingsPause.None ? smeltSharePercent : 0;
            GuardRules = guardRules ?? SmeltGuardRules.Default;
            Refine = refine ?? RefinePolicy.HighestTier;
            Pause = pause;
        }

        /// <summary>The same settings for a run that only refines.</summary>
        public SmithingRunOptions WithoutSmelting() => new SmithingRunOptions(0, GuardRules, Refine, Pause);
    }
}
