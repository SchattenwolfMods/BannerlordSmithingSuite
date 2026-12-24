namespace SmithingSuite.Logic
{
    /// <summary>Immutable totals of one wait: what the smiths did across all ticks.</summary>
    public sealed class WaitSummaryData
    {
        public int Refined { get; }
        public int Smelted { get; }
        public int StaminaSpent { get; }

        /// <summary>Ticks that executed something.</summary>
        public int Ticks { get; }

        public WaitSummaryData(int refined, int smelted, int staminaSpent, int ticks)
        {
            Refined = refined;
            Smelted = smelted;
            StaminaSpent = staminaSpent;
            Ticks = ticks;
        }
    }

    /// <summary>
    /// Engine-free accumulator of the wait ticks, flushed into one player message when the wait ends.
    /// Counts are what was actually executed (RunOutcome), also when the tick hit its action cap.
    /// </summary>
    public sealed class WaitSummary
    {
        private int _refined;
        private int _smelted;
        private int _staminaSpent;
        private int _ticks;

        public bool HasContent => _ticks > 0;

        /// <summary>Adds one tick; a stale tick or one that executed nothing adds nothing.</summary>
        public void Add(RunOutcome outcome)
        {
            if (outcome == null || outcome.IsStale || outcome.Report == null || outcome.Report.NothingHappened)
            {
                return;
            }

            int refined = outcome.Report.TotalRefined;
            int smelted = outcome.Report.TotalSmelted;
            int spent = outcome.Report.TotalStaminaSpent;

            if (refined <= 0 && smelted <= 0)
            {
                return;
            }

            _ticks++;
            _refined += refined;
            _smelted += smelted;
            _staminaSpent += spent;
        }

        /// <summary>
        /// Adds the work of a tick that threw: only counts are known then. Adds nothing when no refine or smelt was done.
        /// </summary>
        public void AddCounts(int refined, int smelted, int staminaSpent)
        {
            if (refined <= 0 && smelted <= 0)
            {
                return;
            }

            _ticks++;
            _refined += refined;
            _smelted += smelted;
            _staminaSpent += staminaSpent;
        }

        public WaitSummaryData Snapshot()
        {
            return new WaitSummaryData(_refined, _smelted, _staminaSpent, _ticks);
        }

        public void Clear()
        {
            _refined = _smelted = _staminaSpent = _ticks = 0;
        }
    }
}
