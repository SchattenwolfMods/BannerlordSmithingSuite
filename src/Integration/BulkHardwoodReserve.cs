namespace SmithingSuite.Integration
{
    /// <summary>
    /// The seam through which a bulk refine (Shift / Ctrl, hold Enter) learns how much Hardwood to keep: the Hardwood
    /// reserve of Slice 19 (MCM "Hardwood Reserve"). 0 = vanilla. A plain single click never asks this seam, and
    /// "Refine missing" does not either (an explicit design order may use the Hardwood).
    /// </summary>
    public static class BulkHardwoodReserve
    {
        public static int Current()
        {
            return SmithingSuiteConfig.HardwoodReserve;
        }
    }
}
