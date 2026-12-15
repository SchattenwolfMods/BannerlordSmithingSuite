using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// One planned smelt: a specific smith performing DoSmelting on a specific roster stack.
    /// Engine-free - the connector resolves the ids to real Hero/EquipmentElement instances.
    /// </summary>
    public sealed class SmeltAction
    {
        public string HeroId { get; }

        /// <summary>The item id of the stack - kept for the trace, which groups and names by item.</summary>
        public string ItemId { get; }

        /// <summary>
        /// The exact roster stack to smelt (see <see cref="SmeltCandidate.StackKey"/>). This, not
        /// <see cref="ItemId"/>, is what the connector executes against, so a guarded <c>Fine</c>
        /// stack of the same item can never be picked up instead of the plain one.
        /// </summary>
        public string StackKey { get; }

        /// <summary>
        /// Why <see cref="SmeltPlanner"/> routed this action to this smith (Refactor B) - set at
        /// the moment of assignment, so it is always exactly the branch the planner took, never a
        /// reconstruction from outside.
        /// </summary>
        public SmeltRoutingReason Reason { get; }

        public SmeltAction(string heroId, string itemId, SmeltRoutingReason reason)
            : this(heroId, itemId, stackKey: null, reason: reason)
        {
        }

        public SmeltAction(string heroId, string itemId, string stackKey, SmeltRoutingReason reason)
        {
            HeroId = heroId;
            ItemId = itemId;
            // Same never-null default as SmeltCandidate.StackKey: no modifier -> item id.
            StackKey = stackKey ?? itemId;
            Reason = reason;
        }
    }

    /// <summary>
    /// The ordered result of <see cref="SmeltPlanner.Plan"/>. The connector executes
    /// <see cref="CharcoalActions"/> first, then <see cref="Actions"/>: the smelts were planned
    /// against the charcoal those refines produce (SPEC-SLICE7 A), so running them in the other
    /// order would let a smelt find the charcoal missing.
    /// </summary>
    public sealed class SmeltPlan
    {
        public IReadOnlyList<SmeltAction> Actions { get; }

        /// <summary>
        /// Wood -&gt; charcoal refines paid from the same smelt stamina budget, planned only so
        /// that the smelts in <see cref="Actions"/> have charcoal to consume. Never null.
        /// </summary>
        public IReadOnlyList<RefineAction> CharcoalActions { get; }

        public SmeltPlan(IReadOnlyList<SmeltAction> actions)
            : this(actions, charcoalActions: null)
        {
        }

        public SmeltPlan(IReadOnlyList<SmeltAction> actions, IReadOnlyList<RefineAction> charcoalActions)
        {
            Actions = actions;
            CharcoalActions = charcoalActions ?? new RefineAction[0];
        }
    }
}
