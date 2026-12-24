namespace SmithingSuite.Logic
{
    /// <summary>
    /// The smelt setting as the logs name it, and which value the proof log named last, so it names it again only when
    /// it changed. Not thread safe (game thread only).
    /// </summary>
    public sealed class SmeltRuleMemory
    {
        private string _last;

        /// <summary>Alternating keys and values: "max_smelt_value", "10000" (0 = no value limit).</summary>
        public static string[] Pairs(SmeltGuardRules rules)
        {
            return new[]
            {
                "max_smelt_value", rules.MaxSmeltValue.ToString(System.Globalization.CultureInfo.InvariantCulture)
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
