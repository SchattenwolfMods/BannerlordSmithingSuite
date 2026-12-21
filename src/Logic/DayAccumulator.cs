using System.Collections.Generic;
using System.Globalization;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// What happened in one in-game day, for the single DAY proof line: runs that changed something,
    /// smelts, refines, stamina spent on smithing, travel stamina recovered (heroes, total) and the net
    /// change per material. Engine-free; <see cref="Format"/> returns null on a day without activity.
    /// </summary>
    public sealed class DayAccumulator
    {
        private readonly HashSet<string> _travelHeroes = new HashSet<string>();
        private readonly int[] _materialDelta = new int[MaterialNames.Count];
        private int _runs;
        private int _smelts;
        private int _refines;
        private int _staminaSpent;
        private int _travelRecovered;
        private int _waitTicks;
        private int _waitRefines;
        private int _waitSmelts;

        public bool HasActivity => _runs > 0 || _travelRecovered > 0 || _waitTicks > 0;

        /// <summary>
        /// A smithing-while-waiting tick that smelted or refined something. Written as wait_ticks/wait_refines/wait_smelts
        /// (only when there was one); <paramref name="staminaSpent"/> is not printed, the per-tick WAIT line carries it.
        /// </summary>
        public void AddWait(int refined, int smelted, int staminaSpent)
        {
            if (smelted <= 0 && refined <= 0)
            {
                return;
            }

            _waitTicks++;
            _waitRefines += refined;
            _waitSmelts += smelted;
        }

        /// <summary>A run that smelted or refined something; <paramref name="before"/>/<paramref name="after"/> may be null.</summary>
        public void AddRun(int smelted, int refined, int staminaSpent, MaterialStock before, MaterialStock after)
        {
            if (smelted <= 0 && refined <= 0)
            {
                return;
            }

            _runs++;
            _smelts += smelted;
            _refines += refined;
            _staminaSpent += staminaSpent;
            if (before != null && after != null)
            {
                for (int ordinal = 0; ordinal < _materialDelta.Length; ordinal++)
                {
                    _materialDelta[ordinal] += after.Get(ordinal) - before.Get(ordinal);
                }
            }
        }

        /// <summary>Stamina one hero recovered while travelling in one hourly tick.</summary>
        public void AddTravel(string heroId, int gain)
        {
            if (gain <= 0)
            {
                return;
            }

            _travelHeroes.Add(heroId ?? string.Empty);
            _travelRecovered += gain;
        }

        /// <summary>
        /// "DAY day=Y1084-S2-D5 runs=2 smelts=14 refines=6 spent=120 travel_heroes=3 travel_stamina=85 mats=Iron2:+4,Charcoal:-1", then resets.
        /// Keys without activity are left out. Null (and nothing reset needed) when nothing happened.
        /// </summary>
        public string Format(string timestamp)
        {
            return Format(timestamp, null);
        }

        /// <summary><paramref name="day"/> is the campaign date the tick closes (written first when given).</summary>
        public string Format(string timestamp, string day)
        {
            if (!HasActivity)
            {
                Reset();
                return null;
            }

            var kv = new List<string>();
            if (!string.IsNullOrEmpty(day))
            {
                kv.Add("day");
                kv.Add(day);
            }

            if (_runs > 0)
            {
                Add(kv, "runs", _runs);
                Add(kv, "smelts", _smelts);
                Add(kv, "refines", _refines);
                Add(kv, "spent", _staminaSpent);
            }

            if (_travelRecovered > 0)
            {
                Add(kv, "travel_heroes", _travelHeroes.Count);
                Add(kv, "travel_stamina", _travelRecovered);
            }

            if (_waitTicks > 0)
            {
                Add(kv, "wait_ticks", _waitTicks);
                Add(kv, "wait_refines", _waitRefines);
                Add(kv, "wait_smelts", _waitSmelts);
            }

            var mats = new List<string>();
            for (int ordinal = 0; ordinal < _materialDelta.Length; ordinal++)
            {
                if (_materialDelta[ordinal] != 0)
                {
                    mats.Add(MaterialNames.Name(ordinal) + ":" + (_materialDelta[ordinal] > 0 ? "+" : string.Empty)
                        + _materialDelta[ordinal].ToString(CultureInfo.InvariantCulture));
                }
            }

            if (mats.Count > 0)
            {
                kv.Add("mats");
                kv.Add(string.Join(",", mats));
            }

            string line = ProofFormat.Line(timestamp, "DAY", kv.ToArray());
            Reset();
            return line;
        }

        public void Reset()
        {
            _travelHeroes.Clear();
            System.Array.Clear(_materialDelta, 0, _materialDelta.Length);
            _runs = _smelts = _refines = _staminaSpent = _travelRecovered = 0;
            _waitTicks = _waitRefines = _waitSmelts = 0;
        }

        private static void Add(List<string> kv, string key, int value)
        {
            kv.Add(key);
            kv.Add(value.ToString(CultureInfo.InvariantCulture));
        }
    }
}
