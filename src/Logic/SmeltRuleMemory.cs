namespace SmithingSuite.Logic
{
    /// <summary>
    /// The two smelt protection settings as the logs name them, and which of them the proof log named last, so it names
    /// them again only when they changed. Not thread safe (game thread only).
    /// </summary>
    public sealed class SmeltRuleMemory
    {
        private string _last;

        /// <summary>Alternating keys and values: "protect_quality", "Masterwork", "keep_crafted", "on".</summary>
        public static string[] Pairs(SmeltGuardRules rules)
        {
            return new[]
            {
                "protect_quality", rules.ProtectFromQuality.ToString(),
                "keep_crafted", ProofFormat.OnOff(rules.KeepPlayerCrafted)
            };
        }

        /// <summary><see cref="Pairs"/> when they differ from the last call (the first call counts), else null.</summary>
        public string[] Changed(SmeltGuardRules rules)
        {
            string[] pairs = Pairs(rules);
            string now = string.Join("|", pairs);
            if (now == _last)
            {
                return null;
            }

            _last = now;
            return pairs;
        }
    }
}
