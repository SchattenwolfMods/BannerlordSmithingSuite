namespace SmithingSuite.Logic
{
    /// <summary>
    /// Defaults that differ between builds. PUBLIC_RELEASE is defined by -p:PublicRelease=true
    /// (tools/package.ps1); dev and rig builds do not set it.
    /// </summary>
    public static class BuildDefaults
    {
        /// <summary>Default of the "Proof log" setting: ON in dev and rig builds, OFF in a public release build.</summary>
#if PUBLIC_RELEASE
        public const bool ProofLogDefault = false;
#else
        public const bool ProofLogDefault = true;
#endif
    }
}
