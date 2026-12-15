using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Logic
{
    public enum OverviewPhase
    {
        Smelt,
        Refine,
        RestSmelt
    }

    /// <summary>One planned action as the overview shows it.</summary>
    public sealed class OverviewAction
    {
        public OverviewPhase Phase { get; }

        public string HeroId { get; }

        /// <summary>"Smelt" or "Refine" - a key the UI maps to words, not display text.</summary>
        public string VerbKey { get; }

        /// <summary>The stack name for a smelt; "" for a refine (see <see cref="Formula"/>).</summary>
        public string Target { get; }

        /// <summary>The formula of a refine (inputs/outputs are material ordinals the UI names); null for a smelt.</summary>
        public RefineFormulaSnapshot Formula { get; }

        /// <summary>
        /// Name of the source enum member: a <see cref="SmeltRoutingReason"/> for smelts, a
        /// <see cref="RefineRoutingReason"/> for refines, <see cref="CharcoalForSmeltingKey"/> for
        /// the charcoal refines a smelt phase planned for its own smelts.
        /// </summary>
        public string ReasonKey { get; }

        public int StaminaCost { get; }

        /// <summary>Quality of the smelted stack (Common for refines), so a Fine and a plain stack of one item differ.</summary>
        public ItemQualityLevel Quality { get; }

        /// <summary>The smelted stack's <see cref="SmeltCandidate.StackKey"/>; null for refine rows.</summary>
        public string StackKey { get; }

        public OverviewAction(OverviewPhase phase, string heroId, string verbKey, string target, RefineFormulaSnapshot formula, string reasonKey, int staminaCost,
            ItemQualityLevel quality = ItemQualityLevel.Common, string stackKey = null)
        {
            StackKey = stackKey;
            Quality = quality;
            Phase = phase;
            HeroId = heroId;
            VerbKey = verbKey;
            Target = target;
            Formula = formula;
            ReasonKey = reasonKey;
            StaminaCost = staminaCost;
        }
    }

    public sealed class OverviewSmith
    {
        public string HeroId { get; }
        public string Name { get; }
        public int StaminaNow { get; }
        public int StaminaMax { get; }

        /// <summary>Now minus the costs of all this smith's actions.</summary>
        public int StaminaAfter { get; }

        /// <summary>In execution order (phase by phase, charcoal refines before the smelts they serve).</summary>
        public IReadOnlyList<OverviewAction> Actions { get; }

        public OverviewSmith(string heroId, string name, int now, int max, int after, IReadOnlyList<OverviewAction> actions)
        {
            HeroId = heroId;
            Name = name;
            StaminaNow = now;
            StaminaMax = max;
            StaminaAfter = after;
            Actions = actions;
        }
    }

    public sealed class OverviewMaterial
    {
        public int Ordinal { get; }
        public int Before { get; }
        public int After { get; }

        public OverviewMaterial(int ordinal, int before, int after)
        {
            Ordinal = ordinal;
            Before = before;
            After = after;
        }
    }

    public sealed class OverviewBlocked
    {
        public string StackName { get; }
        public int Count { get; }
        public string ReasonKey { get; }

        public ItemQualityLevel Quality { get; }

        public OverviewBlocked(string stackName, int count, string reasonKey, ItemQualityLevel quality = ItemQualityLevel.Common)
        {
            Quality = quality;
            StackName = stackName;
            Count = count;
            ReasonKey = reasonKey;
        }
    }

    /// <summary>
    /// Engine-free mapping of a <see cref="RunPreview"/> to the rows of the overview window (like
    /// <c>AdvisorPresentation</c>), so everything the player reads there is unit-tested and the
    /// view models only bind it. Holds no text: keys are enum member names, the UI renders words.
    /// </summary>
    public sealed class OverviewPresentation
    {
        public const string CharcoalForSmeltingKey = "CharcoalForSmelting";

        /// <summary>
        /// True for the reason keys that only explain which smith got a step (a tie-break, a fallback, "only smith who can").
        /// With a single smith in the party they say nothing, so the window leaves them out. The perk reasons (Curious/Practical
        /// Smelter) and <see cref="CharcoalForSmeltingKey"/> describe the step itself and always show.
        /// </summary>
        public static bool IsAssignmentOnlyReason(string reasonKey)
        {
            switch (reasonKey)
            {
                case "OnlyCandidate":
                case "RosterOrder":
                case "LowerCost":
                case "HigherYield":
                case "FallbackNoPerkedSmith":
                case "FallbackPerkedSmithAtCapacity":
                    return true;
                default:
                    return false;
            }
        }

        public int SmeltSharePercent { get; }
        public IReadOnlyList<OverviewSmith> Smiths { get; }
        public IReadOnlyList<OverviewMaterial> Materials { get; }
        public IReadOnlyList<OverviewBlocked> Blocked { get; }

        /// <summary>True when there is nothing to execute (the Execute button stays disabled).</summary>
        public bool IsEmpty { get; }

        private OverviewPresentation(int share, IReadOnlyList<OverviewSmith> smiths, IReadOnlyList<OverviewMaterial> materials,
            IReadOnlyList<OverviewBlocked> blocked, bool isEmpty)
        {
            SmeltSharePercent = share;
            Smiths = smiths;
            Materials = materials;
            Blocked = blocked;
            IsEmpty = isEmpty;
        }

        public static OverviewPresentation From(RunPreview preview)
        {
            var actions = new List<OverviewAction>();
            AddSmeltPhase(actions, preview.Smelt, OverviewPhase.Smelt, preview);
            foreach (RefineAction action in preview.Refine.Actions)
            {
                actions.Add(RefineRow(OverviewPhase.Refine, action, action.Reason.ToString(), preview));
            }

            AddSmeltPhase(actions, preview.Rest, OverviewPhase.RestSmelt, preview);

            // Rows are built in phase order, so a per-smith filter keeps execution order. Costs
            // come from the smith's own declared costs - the same numbers RunState.Apply spends.
            var smiths = new List<OverviewSmith>();
            foreach (SmithSnapshot smith in preview.Before.Smiths)
            {
                List<OverviewAction> own = actions.Where(a => a.HeroId == smith.HeroId).ToList();
                // The end state is the simulation's single answer; the sum of costs is what the
                // tests cross-check it against.
                SmithSnapshot after = preview.After.Smiths.First(s => s.HeroId == smith.HeroId);
                smiths.Add(new OverviewSmith(smith.HeroId, smith.Name, smith.Stamina, smith.MaxStamina, after.Stamina, own));
            }

            var materials = new List<OverviewMaterial>();
            for (int ordinal = 0; ordinal < 9; ordinal++)
            {
                materials.Add(new OverviewMaterial(ordinal, preview.Before.Stock.Get(ordinal), preview.After.Stock.Get(ordinal)));
            }

            var blocked = preview.Blocked
                .Select(b => new OverviewBlocked(b.Candidate.Name, b.Candidate.Count, b.Reason.ToString(), b.Candidate.Quality))
                .ToList();

            return new OverviewPresentation(preview.SmeltSharePercent, smiths, materials, blocked, preview.IsEmpty);
        }

        private static SmithSnapshot SmithOf(RunPreview preview, string heroId)
        {
            SmithSnapshot smith = preview.Before.Smiths.FirstOrDefault(s => s.HeroId == heroId);
            if (smith == null)
            {
                throw new InvalidOperationException("OverviewPresentation: planned action for unknown smith '" + heroId + "'.");
            }

            return smith;
        }

        private static void AddSmeltPhase(List<OverviewAction> rows, SmeltPlan plan, OverviewPhase phase, RunPreview preview)
        {
            foreach (RefineAction action in plan.CharcoalActions)
            {
                rows.Add(RefineRow(phase, action, CharcoalForSmeltingKey, preview));
            }

            foreach (SmeltAction action in plan.Actions)
            {
                SmithSnapshot smith = SmithOf(preview, action.HeroId);
                SmeltCandidate stack = preview.Before.Candidates.FirstOrDefault(c => c.StackKey == action.StackKey);
                rows.Add(new OverviewAction(phase, action.HeroId, "Smelt", stack != null ? stack.Name : action.ItemId, null,
                    action.Reason.ToString(), smith.SmeltEnergyCost,
                    stack != null ? stack.Quality : ItemQualityLevel.Common, action.StackKey));
            }
        }

        private static OverviewAction RefineRow(OverviewPhase phase, RefineAction action, string reasonKey, RunPreview preview)
        {
            SmithSnapshot smith = SmithOf(preview, action.HeroId);
            RefineFormulaSnapshot formula = smith.RefineFormulas.FirstOrDefault(f => f.FormulaIndex == action.FormulaIndex);
            return new OverviewAction(phase, action.HeroId, "Refine", "", formula, reasonKey, smith.RefineEnergyCost);
        }
    }
}
