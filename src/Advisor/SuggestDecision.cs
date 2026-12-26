using System.Collections.Generic;

namespace SmithingSuite.Advisor
{
    /// <summary>What a click on Suggest Best led to. Keys, not sentences: the UI layer words them.</summary>
    public enum SuggestOutcome
    {
        /// <summary>Nothing is known about the design on screen.</summary>
        None = 0,

        /// <summary>Another, verified design was found: <see cref="SuggestDecision.Operations"/> set it.</summary>
        Found = 1,

        /// <summary>The design on screen is the best one found.</summary>
        NothingBetter = 2,

        /// <summary>No design examined passes the active crafting order.</summary>
        NoOrderMatch = 3,

        /// <summary>No buildable design was found.</summary>
        NothingBuildable = 4,

        /// <summary>The template has no unlocked parts at all.</summary>
        NoUnlockedParts = 5,

        /// <summary>A slot has no unlocked part for the usage (<see cref="SuggestDecision.MissingSlots"/>).</summary>
        NoPartsForUsage = 6,

        /// <summary>Every evaluation of the search threw: nothing is known, and the log says why.</summary>
        SearchFailed = 7,

        /// <summary>"Craftable only" is ticked and no design within the smith's skill was found.</summary>
        NoneWithinSkill = 8
    }

    /// <summary>
    /// The advisor's decision after one click: what to set, or why nothing is set. A refusal never carries
    /// operations, so an unverified design cannot be set by mistake.
    /// </summary>
    public sealed class SuggestDecision
    {
        /// <summary>"Nothing known": the button is on and explains what it does.</summary>
        public static readonly SuggestDecision Unknown = new SuggestDecision(SuggestOutcome.None);

        public SuggestOutcome Outcome { get; }

        /// <summary>
        /// The steps that set the found design, by slot. Empty unless <see cref="Outcome"/> is
        /// <see cref="SuggestOutcome.Found"/>; empty even then if the design cannot be expressed as steps.
        /// </summary>
        public IReadOnlyList<ApplyOperation> Operations { get; }

        /// <summary>Difficulty of the found design; 0 without one.</summary>
        public int Difficulty { get; }

        /// <summary>The selected smith's crafting skill.</summary>
        public int Skill { get; }

        /// <summary>The slots without a fitting part (<see cref="SuggestOutcome.NoPartsForUsage"/>), else empty.</summary>
        public IReadOnlyList<AdvisorPieceKind> MissingSlots { get; }

        /// <summary>The usage the missing slots belong to; null otherwise.</summary>
        public string UsageId { get; }

        public SuggestDecision(SuggestOutcome outcome, IReadOnlyList<ApplyOperation> operations = null,
            int difficulty = 0, int skill = 0, IReadOnlyList<AdvisorPieceKind> missingSlots = null, string usageId = null)
        {
            Outcome = outcome;
            Operations = operations ?? new ApplyOperation[0];
            Difficulty = difficulty;
            Skill = skill;
            MissingSlots = missingSlots ?? new AdvisorPieceKind[0];
            UsageId = usageId;
        }

        /// <summary>The found design is above the smith's skill, which costs quality odds.</summary>
        public bool NeedsMoreSkill
        {
            get { return Outcome == SuggestOutcome.Found && Difficulty > Skill; }
        }

        /// <summary>Asking again for the same design cannot change the answer, so the button is off.</summary>
        public bool IsFinal
        {
            get { return Outcome != SuggestOutcome.None && Outcome != SuggestOutcome.Found && Outcome != SuggestOutcome.SearchFailed; }
        }
    }

    /// <summary>
    /// Remembers the last decision together with the design it was made for. It is recalled only while that very
    /// design is on screen: any part, size, smith skill, usage, order or context change makes it unknown again,
    /// and going back (Undo) recalls it.
    /// </summary>
    public sealed class SuggestMemory
    {
        private SuggestDecision _decision = SuggestDecision.Unknown;
        private DesignFingerprint _design;
        private MountedContext _context;

        public void Remember(SuggestDecision decision, DesignFingerprint design, MountedContext context)
        {
            _decision = decision;
            _design = design;
            _context = context;
        }

        public void Clear()
        {
            _decision = SuggestDecision.Unknown;
        }

        public SuggestDecision Recall(DesignFingerprint live, MountedContext context)
        {
            // For an order the search rates the order's own usage, whatever the panel shows.
            bool sameUsage = live.OrderKey != null || live.UsageId == _design.UsageId;
            return context == _context && sameUsage && live.OrderKey == _design.OrderKey && live.Skill == _design.Skill
                && live.TemplateId == _design.TemplateId && live.Blade.Equals(_design.Blade) && live.Guard.Equals(_design.Guard)
                && live.Handle.Equals(_design.Handle) && live.Pommel.Equals(_design.Pommel)
                ? _decision
                : SuggestDecision.Unknown;
        }
    }
}
