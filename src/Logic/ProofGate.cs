namespace SmithingSuite.Logic
{
    /// <summary>
    /// Engine-free decision whether a proof line is written. The live MCM value wins when the settings
    /// exist; the static config is the fallback (tests, rig, before MCM is up). The session header, the
    /// CONFIG line and errors are always written.
    /// </summary>
    public static class ProofGate
    {
        public static bool ShouldWrite(bool? mcmValue, bool configValue, bool isHeaderOrError)
        {
            return isHeaderOrError || (mcmValue ?? configValue);
        }
    }
}
