namespace SmithingSuite.Logic
{
    /// <summary>
    /// Why a <see cref="RefineAction"/> went to the smith it went to (SPEC-SLICE7 B). Recorded by
    /// the planner at the moment of assignment - like <see cref="SmeltRoutingReason"/> - so the
    /// stated reason IS the branch taken, never a reconstruction from outside.
    ///
    /// Definition: when an action is assigned, the planner looks at the runner-up - the
    /// best-ranked equivalent action of a DIFFERENT smith who has stamina for it right now.
    /// "Equivalent" means the same kind of step: for a charcoal step, any applicable
    /// charcoal-producing formula; for an iron step, any applicable iron formula of the same
    /// highest output tier (a lower tier is not equivalent - tier is decided before routing). The
    /// reason is the first ranking key on which the chosen action beats that runner-up:
    /// yield, then refine cost, else roster order. If no other smith could do an equivalent
    /// action at all, the reason is <see cref="OnlyCandidate"/> (nothing was compared). Where a
    /// step has a viability check (a charcoal refine must leave some smith able to pay the action
    /// it is made for), only options that pass it count, as the choice and as the runner-up.
    /// </summary>
    public enum RefineRoutingReason
    {
        /// <summary>
        /// The chosen smith's formula yields more of the primary output than the runner-up's
        /// (e.g. CharcoalMaker: 3 charcoal instead of 1; IronMaker: 3 Iron1 instead of 2).
        /// </summary>
        HigherYield,

        /// <summary>
        /// Same yield as the runner-up, but the chosen smith's refine cost is lower
        /// (PracticalRefiner) - the same stamina buys more refines.
        /// </summary>
        LowerCost,

        /// <summary>
        /// Same yield and same cost as the runner-up, and the chosen smith comes first in the
        /// roster.
        /// </summary>
        RosterOrder,

        /// <summary>
        /// No other smith could do an equivalent action at all - nothing was compared.
        /// </summary>
        OnlyCandidate
    }
}
