namespace SmithingSuite.Integration
{
    /// <summary>
    /// The seam through which a bulk refine (Shift / Ctrl, hold Enter) learns how much iron ore to keep: the ore
    /// reserve of Slice 20 (MCM "Ore Reserve"). 0 = vanilla. A plain single click never asks this seam, and
    /// "Refine missing" does not either (an explicit design order may use the ore).
    /// </summary>
    public static class BulkOreReserve
    {
        public static int Current()
        {
            return SmithingSuiteConfig.OreReserve;
        }
    }
}
