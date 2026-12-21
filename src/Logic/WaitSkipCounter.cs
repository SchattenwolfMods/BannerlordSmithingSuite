using System.Collections.Generic;
using System.Globalization;

namespace SmithingSuite.Logic
{
    /// <summary>Counts skipped wait ticks by reason for the WAIT-END line: "off:2,nothing:5".</summary>
    public sealed class WaitSkipCounter
    {
        private static readonly WaitSkipReason[] Order =
        {
            WaitSkipReason.Off, WaitSkipReason.NotWaiting, WaitSkipReason.NotInTown, WaitSkipReason.CannotCraft,
            WaitSkipReason.Siege, WaitSkipReason.Screen, WaitSkipReason.SelfDisabled
        };

        private readonly Dictionary<WaitSkipReason, int> _gate = new Dictionary<WaitSkipReason, int>();
        private int _nothing;
        private int _stale;

        public void Add(WaitSkipReason reason)
        {
            if (reason == WaitSkipReason.None)
            {
                return;
            }

            int count;
            _gate.TryGetValue(reason, out count);
            _gate[reason] = count + 1;
        }

        /// <summary>A tick the gate let through that had nothing to do.</summary>
        public void AddNothing()
        {
            _nothing++;
        }

        /// <summary>A tick whose plan went stale before it could run.</summary>
        public void AddStale()
        {
            _stale++;
        }

        public static string Code(WaitSkipReason reason)
        {
            switch (reason)
            {
                case WaitSkipReason.Off: return "off";
                case WaitSkipReason.NotWaiting: return "not-waiting";
                case WaitSkipReason.NotInTown: return "not-in-town";
                case WaitSkipReason.CannotCraft: return "cannot-craft";
                case WaitSkipReason.Siege: return "siege";
                case WaitSkipReason.Screen: return "screen";
                case WaitSkipReason.SelfDisabled: return "self-disabled";
                default: return "none";
            }
        }

        /// <summary>Gate reasons in fixed order, then "nothing", then "stale"; "-" when no skip was counted.</summary>
        public string Format()
        {
            var parts = new List<string>();
            foreach (WaitSkipReason reason in Order)
            {
                int count;
                if (_gate.TryGetValue(reason, out count) && count > 0)
                {
                    parts.Add(Code(reason) + ":" + count.ToString(CultureInfo.InvariantCulture));
                }
            }

            if (_nothing > 0)
            {
                parts.Add("nothing:" + _nothing.ToString(CultureInfo.InvariantCulture));
            }

            if (_stale > 0)
            {
                parts.Add("stale:" + _stale.ToString(CultureInfo.InvariantCulture));
            }

            return parts.Count == 0 ? "-" : string.Join(",", parts);
        }

        public void Clear()
        {
            _gate.Clear();
            _nothing = 0;
            _stale = 0;
        }
    }
}
