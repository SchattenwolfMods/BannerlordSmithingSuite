namespace SmithingSuite.Advisor
{
    /// <summary>How the design on screen relates to the stored suggestion.</summary>
    public enum SuggestionState
    {
        /// <summary>The design the suggestion was computed from: it can be applied.</summary>
        Applicable,

        /// <summary>The design equals the suggestion (after Apply).</summary>
        Applied,

        /// <summary>Any other design: the suggestion no longer belongs to what is on screen.</summary>
        Stale
    }

    /// <summary>
    /// The advisor panel is docked and non-modal (T-0739), so the player can change the design while a
    /// suggestion is stored. It stays valid only for the design it was computed from (also after Undo)
    /// and for the suggestion itself. The smith's skill is not compared here: a smith switch is
    /// refused by <see cref="AdvisorApplyPlanner"/>.
    /// </summary>
    public static class SuggestionValidity
    {
        public static SuggestionState Assess(DesignCandidate suggestion, DesignFingerprint baseline, DesignFingerprint live)
        {
            // A suggestion was searched and rated for one usage; under another one it says nothing. For an order that
            // usage is the order's own, whatever the panel showed, so the order identifies it.
            if (baseline.OrderKey != live.OrderKey || (live.OrderKey == null && baseline.UsageId != live.UsageId))
            {
                return SuggestionState.Stale;
            }

            if (SameDesign(baseline, live))
            {
                return SuggestionState.Applicable;
            }

            ApplyPlan plan = AdvisorApplyPlanner.Plan(suggestion, live.ToCandidate(), live.TemplateId);
            return plan.Availability == ApplyAvailability.AlreadyCurrent ? SuggestionState.Applied : SuggestionState.Stale;
        }

        private static bool SameDesign(DesignFingerprint a, DesignFingerprint b)
        {
            return a.TemplateId == b.TemplateId && a.Blade.Equals(b.Blade) && a.Guard.Equals(b.Guard)
                && a.Handle.Equals(b.Handle) && a.Pommel.Equals(b.Pommel);
        }
    }
}
