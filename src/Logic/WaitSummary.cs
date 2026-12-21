using System;

namespace SmithingSuite.Logic
{
    /// <summary>Immutable totals of one wait: what the smiths did across all ticks.</summary>
    public sealed class WaitSummaryData
    {
        public int Refined { get; }
        public int Smelted { get; }
        public int StaminaSpent { get; }

        /// <summary>Net change of Iron 1..6 (index 0 = Iron 1), summed over the ticks.</summary>
        public int[] IronGainByTier { get; }

        /// <summary>Ticks that executed something.</summary>
        public int Ticks { get; }

        public WaitSummaryData(int refined, int smelted, int staminaSpent, int[] ironGainByTier, int ticks)
        {
            Refined = refined;
            Smelted = smelted;
            StaminaSpent = staminaSpent;
            IronGainByTier = (int[])ironGainByTier.Clone();
            Ticks = ticks;
        }
    }

    /// <summary>
    /// Engine-free accumulator of the wait ticks, flushed into one player message when the wait ends.
    /// Counts are what was actually executed (RunOutcome), also when the tick hit its action cap.
    /// </summary>
    public sealed class WaitSummary
    {
        public const int IronTiers = 6;

        private readonly int[] _ironGain = new int[IronTiers];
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

            int refined = 0;
            int smelted = 0;
            int spent = 0;
            foreach (RunReportEntry entry in outcome.Report.Entries)
            {
                refined += entry.Refined;
                smelted += entry.Smelted;
                spent += entry.StaminaSpent;
            }

            if (refined <= 0 && smelted <= 0)
            {
                return;
            }

            _ticks++;
            _refined += refined;
            _smelted += smelted;
            _staminaSpent += spent;
            if (outcome.MaterialsBefore != null && outcome.MaterialsAfter != null)
            {
                for (int tier = 1; tier <= IronTiers; tier++)
                {
                    _ironGain[tier - 1] += outcome.MaterialsAfter.Get(tier) - outcome.MaterialsBefore.Get(tier);
                }
            }
        }

        /// <summary>
        /// Adds the work of a tick that threw: only counts are known then (no material snapshot), so the iron tiers stay
        /// untouched. Adds nothing when no refine or smelt was done.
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
            return new WaitSummaryData(_refined, _smelted, _staminaSpent, _ironGain, _ticks);
        }

        public void Clear()
        {
            Array.Clear(_ironGain, 0, _ironGain.Length);
            _refined = _smelted = _staminaSpent = _ticks = 0;
        }
    }
}
