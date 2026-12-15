using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>A stack the guards refuse to smelt, with the reason - shown, never planned.</summary>
    public sealed class BlockedStack
    {
        public SmeltCandidate Candidate { get; }
        public SmeltBlockReason Reason { get; }

        public BlockedStack(SmeltCandidate candidate, SmeltBlockReason reason)
        {
            Candidate = candidate;
            Reason = reason;
        }
    }

    /// <summary>
    /// The complete plan of one run, computed against simulated state and replayed by
    /// <see cref="SmithingRun.Execute(ISmithingConnector, RunPreview, ISmithingTrace)"/>: SMELT
    /// (budgeted, charcoal refines inside), REFINE, REST SMELT, plus the state before and after.
    /// Immutable; building it calls no connector action (AC1).
    /// </summary>
    public sealed class RunPreview
    {
        public SmeltPlan Smelt { get; }
        public RefinePlan Refine { get; }

        /// <summary>The REST SMELT phase; an empty plan when it is skipped (share 0 or nobody can pay a smelt).</summary>
        public SmeltPlan Rest { get; }

        public RunState Before { get; }
        public RunState After { get; }

        /// <summary>Stacks with a guard reason other than None, in candidate order.</summary>
        public IReadOnlyList<BlockedStack> Blocked { get; }

        /// <summary>The options this plan was computed with (share and guard rules).</summary>
        public SmithingRunOptions Options { get; }

        /// <summary>
        /// Stack keys the player left out of this plan (a planning input; <see cref="Before"/> and the
        /// fingerprint are unfiltered). Never null.
        /// </summary>
        public IReadOnlyCollection<string> ExcludedStacks { get; }

        public int SmeltSharePercent => Options.SmeltSharePercent;

        /// <summary><see cref="RunFingerprint"/> of <see cref="Before"/>.</summary>
        public string Fingerprint { get; }

        /// <summary>True when no phase plans any action.</summary>
        public bool IsEmpty => Smelt.Actions.Count == 0 && Smelt.CharcoalActions.Count == 0
            && Refine.Actions.Count == 0 && Rest.Actions.Count == 0 && Rest.CharcoalActions.Count == 0;

        public RunPreview(
            SmeltPlan smelt, RefinePlan refine, SmeltPlan rest, RunState before, RunState after,
            IReadOnlyList<BlockedStack> blocked, SmithingRunOptions options, IEnumerable<string> excludedStacks = null)
        {
            Smelt = smelt;
            Refine = refine;
            Rest = rest;
            Before = before;
            After = after;
            Blocked = blocked;
            Options = options;
            ExcludedStacks = new List<string>(excludedStacks ?? new string[0]).AsReadOnly();
            Fingerprint = RunFingerprint.Of(before);
        }
    }
}
