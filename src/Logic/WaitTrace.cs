using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Silent <see cref="ISmithingTrace"/> for the wait tick: no log line, no screen message, no phase trace.
    /// It only keeps the run totals (the run reports them once per run through SmeltedToScreen/RefinedToScreen)
    /// and the report, for the single WAIT proof line and the end-of-wait summary.
    /// </summary>
    public sealed class WaitTrace : ISmithingTrace
    {
        public int Smelted { get; private set; }
        public int Refined { get; private set; }

        /// <summary>
        /// Smelts, refines and stamina of the actions handed to <see cref="ActionsPerformed"/>, summed over all calls.
        /// Used when a run throws: the run only reports the actions done so far through this hook (no report, no
        /// material snapshot), so only these counts - no stamina before/after or material changes - are available.
        /// </summary>
        public int PerformedSmelted { get; private set; }
        public int PerformedRefined { get; private set; }
        public int PerformedStamina { get; private set; }

        /// <summary>The run report, when the run produced one (something was executed).</summary>
        public RunReport Report { get; private set; }

        public void SmeltedToScreen(int count) => Smelted = count;

        public void RefinedToScreen(int count) => Refined = count;

        public void RunSummary(RunReport report) => Report = report;

        public void Section(string title) { }
        public void Line(string message) { }
        public void SmithPool(IReadOnlyList<SmithSnapshot> smiths) { }
        public void StaminaBudgetHeader(int sharePercent) { }
        public void StaminaBudgetEntry(SmithSnapshot fullSmith, SmithSnapshot budgetedSmith) { }
        public void SmeltCandidates(IReadOnlyList<SmeltCandidate> candidates, SmeltGuardRules rules) { }
        public void SmeltPlanResult(SmeltPlan plan, IReadOnlyList<SmithSnapshot> smiths, IReadOnlyList<SmeltCandidate> candidates) { }
        public void SmeltedTotals(Dictionary<string, int> smeltedCountByHero, IReadOnlyList<SmithSnapshot> smiths) { }
        public void RefineSmithPool(IReadOnlyList<SmithSnapshot> smiths) { }
        public void MaterialStockSnapshot(string label, MaterialStock stock) { }
        public void RefinePlanResult(RefinePlan plan, IReadOnlyList<SmithSnapshot> smiths) { }
        public void ActionsPerformed(ProofActionLog actions)
        {
            if (actions == null)
            {
                return;
            }

            PerformedSmelted += actions.SmeltCount;
            PerformedRefined += actions.RefineCount;
            PerformedStamina += actions.StaminaSpent;
        }
    }
}
