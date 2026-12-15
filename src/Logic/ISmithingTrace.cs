using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Diagnostics sink for one <see cref="SmithingRun.Execute"/> call. Engine-free by design, so
    /// the orchestration in <see cref="SmithingRun"/> never needs to know about SmithingLog,
    /// TextObject, or SmithingSuiteConfig's verbosity flags - it just reports what happened, in
    /// the same order it happened. SmithingBehavior supplies the real, SmithingLog-backed
    /// implementation (see Integration/SmithingLogTrace.cs); tests supply a no-op or recording one.
    ///
    /// Each method mirrors, 1:1, a log line (or block of lines) SmithingBehavior used to emit
    /// directly - see SmithingLogTrace for the exact formatting and verbosity gating, which must
    /// stay byte-identical to what it replaced.
    /// </summary>
    public interface ISmithingTrace
    {
        /// <summary>A visually separated section header, e.g. "SMELT phase".</summary>
        void Section(string title);

        /// <summary>One free-form timestamped line.</summary>
        void Line(string message);

        /// <summary>
        /// Posts a short "smelted N item(s)" message to the in-game message log - once per run,
        /// with the total over every smelt phase. A no-op when count is 0, so the aggregate
        /// "nothing to do" message never gets doubled up by an unconditional zero-count line on
        /// the common exhausted-stamina click.
        /// </summary>
        void SmeltedToScreen(int count);

        /// <summary>
        /// Refine counterpart to <see cref="SmeltedToScreen"/>: once per run, every refine counted
        /// (the charcoal refines of the smelt phases included), matching the run report.
        /// </summary>
        void RefinedToScreen(int count);

        void SmithPool(IReadOnlyList<SmithSnapshot> smiths);
        void StaminaBudgetHeader(int sharePercent);
        void StaminaBudgetEntry(SmithSnapshot fullSmith, SmithSnapshot budgetedSmith);
        /// <summary>
        /// The candidate stacks a smelt phase sees, guarded ones included. <paramref name="rules"/>
        /// is passed so the trace can show each blocked stack's reason via
        /// <see cref="SmeltGuard.Evaluate"/> - the same call the planner filters with.
        /// </summary>
        void SmeltCandidates(IReadOnlyList<SmeltCandidate> candidates, SmeltGuardRules rules);

        /// <summary>
        /// The smelt plan. <paramref name="plan"/> also carries <see cref="SmeltPlan.CharcoalActions"/>
        /// (wood -&gt; charcoal refines executed before the smelts) - render them from there.
        /// </summary>
        void SmeltPlanResult(SmeltPlan plan, IReadOnlyList<SmithSnapshot> smiths, IReadOnlyList<SmeltCandidate> candidates);
        void SmeltedTotals(Dictionary<string, int> smeltedCountByHero, IReadOnlyList<SmithSnapshot> smiths);

        void RefineSmithPool(IReadOnlyList<SmithSnapshot> smiths);
        void MaterialStockSnapshot(string label, MaterialStock stock);
        void RefinePlanResult(RefinePlan plan, IReadOnlyList<SmithSnapshot> smiths);

        /// <summary>
        /// The actions one replay performed, folded per smith and identical item/recipe (proof log SMELT/REFINE
        /// lines). Called once per replay, after it, and only when something was performed.
        /// </summary>
        void ActionsPerformed(ProofActionLog actions);

        /// <summary>The verbose "RUN SUMMARY" section, one line per hero in <paramref name="report"/>.</summary>
        void RunSummary(RunReport report);
    }
}
