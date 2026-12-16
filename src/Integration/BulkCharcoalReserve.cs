namespace SmithingSuite.Integration
{
    /// <summary>
    /// The one seam through which a bulk smelt or refine (Shift / Ctrl, Slice 16 D2) learns how much charcoal to keep:
    /// the charcoal reserve of Slice 15 (MCM "Charcoal reserve"). 0 = vanilla, a bulk step may use the last charcoal.
    /// A plain single click never asks this seam and stays exactly vanilla.
    /// </summary>
    public static class BulkCharcoalReserve
    {
        public static int Current()
        {
            return SmithingSuiteConfig.CharcoalReserve;
        }
    }
}
