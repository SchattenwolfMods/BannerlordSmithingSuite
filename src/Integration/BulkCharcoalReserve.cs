namespace SmithingSuite.Integration
{
    /// <summary>
    /// The one seam through which a bulk smelt (Shift / Ctrl, Slice 16 D2) learns how much charcoal to keep. Slice 15's
    /// charcoal reserve setting does not exist on this branch, so it is 0 (= vanilla: a bulk step may use the last
    /// charcoal). When both slices are on main, return the setting here and nothing else changes.
    /// </summary>
    public static class BulkCharcoalReserve
    {
        public static int Current()
        {
            return 0;
        }
    }
}
