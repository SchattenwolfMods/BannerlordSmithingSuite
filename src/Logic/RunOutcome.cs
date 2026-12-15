namespace SmithingSuite.Logic
{
    /// <summary>
    /// The result of executing a <see cref="RunPreview"/>: either it ran (with the usual report) or
    /// the live state no longer matched the preview and nothing was executed (D4).
    /// </summary>
    public sealed class RunOutcome
    {
        /// <summary>True when the state changed since the preview; nothing was executed and <see cref="Report"/> is null.</summary>
        public bool IsStale { get; }

        public RunReport Report { get; }

        /// <summary>Actions the preview contained.</summary>
        public int Planned { get; }

        /// <summary>Actions the game performed.</summary>
        public int Executed { get; }

        /// <summary>Planned actions the game refused (<see cref="Planned"/> minus <see cref="Executed"/>).</summary>
        public int Refused => Planned - Executed;

        private RunOutcome(bool isStale, RunReport report, int planned, int executed)
        {
            IsStale = isStale;
            Report = report;
            Planned = planned;
            Executed = executed;
        }

        public static RunOutcome Stale => new RunOutcome(true, null, 0, 0);

        public static RunOutcome Done(RunReport report, int planned, int executed) => new RunOutcome(false, report, planned, executed);
    }
}
