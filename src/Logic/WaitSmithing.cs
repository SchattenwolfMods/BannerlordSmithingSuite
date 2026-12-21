namespace SmithingSuite.Logic
{
    /// <summary>Which part of the Auto plan the waiting feature may run (SmithingSuite "smithing while waiting").</summary>
    public enum WaitScope
    {
        RefineOnly,
        RefineAndSmelt
    }

    /// <summary>Constants of the smithing-while-waiting feature.</summary>
    public static class WaitSmithing
    {
        /// <summary>Most actions (refines and smelts) one hourly tick may execute; the rest waits for the next tick.</summary>
        public const int MaxActionsPerTick = 200;

        /// <summary>Consecutive failed ticks after which the feature switches itself off for the session.</summary>
        public const int MaxConsecutiveFailures = 3;
    }
}
