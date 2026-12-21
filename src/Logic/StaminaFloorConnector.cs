using System;
using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Decorates a connector so every smith reports <c>keepStamina</c> less stamina (clamped at 0): planner,
    /// fingerprint and replay all see the reduced value consistently and so never spend the kept part, while
    /// ExecuteRefine/ExecuteSmelt still re-check the real stamina. Everything else is delegated unchanged.
    /// With <c>keepStamina &lt;= 0</c> the inner snapshots are returned as they are (same instances).
    /// </summary>
    public sealed class StaminaFloorConnector : ISmithingConnector
    {
        private readonly ISmithingConnector _inner;
        private readonly int _keepStamina;

        public StaminaFloorConnector(ISmithingConnector inner, int keepStamina)
        {
            _inner = inner ?? throw new ArgumentNullException(nameof(inner));
            _keepStamina = keepStamina;
        }

        public IReadOnlyList<SmithSnapshot> GetSmiths()
        {
            IReadOnlyList<SmithSnapshot> smiths = _inner.GetSmiths();
            if (_keepStamina <= 0)
            {
                return smiths;
            }

            var reduced = new List<SmithSnapshot>(smiths.Count);
            foreach (SmithSnapshot smith in smiths)
            {
                reduced.Add(smith.WithStaminaBudget(smith.Stamina - _keepStamina));
            }

            return reduced;
        }

        public IReadOnlyList<SmeltCandidate> GetSmeltCandidates() => _inner.GetSmeltCandidates();

        public bool ExecuteSmelt(string heroId, string stackKey) => _inner.ExecuteSmelt(heroId, stackKey);

        public MaterialStock GetMaterialStock() => _inner.GetMaterialStock();

        public bool ExecuteRefine(string heroId, int formulaIndex) => _inner.ExecuteRefine(heroId, formulaIndex);

        public void Report(string message, ReportTone tone = ReportTone.Neutral) => _inner.Report(message, tone);
    }
}
