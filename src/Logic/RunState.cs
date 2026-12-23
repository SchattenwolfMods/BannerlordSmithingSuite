using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// An immutable picture of everything one run changes: the smiths (stamina), the smeltable
    /// stacks (counts) and the nine material counts. A preview is computed by applying planned
    /// actions to a state, one <see cref="Apply(SmeltAction)"/> at a time, so "what the window
    /// shows" and "what the planners saw when they planned the next phase" are the same numbers.
    ///
    /// Apply uses the DECLARED costs and outputs (smith cost fields, <see cref="SmeltCandidate.Output"/>,
    /// the formula) - the same facts the live connector re-checks - so a simulation that disagrees
    /// with the game shows up as a failing equivalence test, not as a silently wrong plan.
    ///
    /// Apply throws <see cref="InvalidOperationException"/> when handed an action the planners can
    /// never produce (unknown hero, stack or formula, a cost above the stamina, a negative stock
    /// or stack count): returning a plausible-looking state there would hide a planner bug.
    ///
    /// Known deviation: <see cref="SmeltCandidate.TemplateHasUnopenedParts"/> is carried over
    /// unchanged, although smelting can open parts in the game. A later phase of the same preview
    /// may therefore still route an item as "research relevant" to a CuriousSmelter after its
    /// template got fully opened - an efficiency loss only, never a correctness one.
    /// </summary>
    public sealed class RunState
    {
        public IReadOnlyList<SmithSnapshot> Smiths { get; }

        /// <summary>Stacks with a positive count, guarded ones included (the live list does the same).</summary>
        public IReadOnlyList<SmeltCandidate> Candidates { get; }

        /// <summary>Never mutate - <see cref="Apply(SmeltAction)"/> clones before changing.</summary>
        public MaterialStock Stock { get; }

        public RunState(IReadOnlyList<SmithSnapshot> smiths, IReadOnlyList<SmeltCandidate> candidates, MaterialStock stock)
        {
            Smiths = smiths ?? new SmithSnapshot[0];
            Candidates = (candidates ?? new SmeltCandidate[0]).Where(candidate => candidate != null && candidate.Count > 0).ToList();
            Stock = (stock ?? new MaterialStock()).Clone();
        }

        /// <summary>Reads the live state once (three connector reads, no side effects).</summary>
        public static RunState Read(ISmithingConnector connector)
        {
            return new RunState(connector.GetSmiths(), connector.GetSmeltCandidates(), connector.GetMaterialStock());
        }

        /// <summary>Stamina minus the smith's smelt cost, stack minus one, stock plus the full smelt output.</summary>
        public RunState Apply(SmeltAction action)
        {
            SmithSnapshot smith = FindSmith(action.HeroId);
            SmeltCandidate stack = Candidates.FirstOrDefault(c => c.StackKey == action.StackKey);
            if (stack == null)
            {
                throw new InvalidOperationException("RunState: smelt of unknown or empty stack '" + action.StackKey + "'.");
            }

            MaterialStock stock = Stock.Clone();
            for (int material = 0; material < stack.Output.Count; material++)
            {
                stock.Set(material, stock.Get(material) + stack.Output[material]);
            }

            RequireNonNegative(stock, "smelt of '" + action.StackKey + "'");

            var candidates = new List<SmeltCandidate>(Candidates.Count);
            foreach (SmeltCandidate candidate in Candidates)
            {
                candidates.Add(candidate == stack ? WithCount(candidate, candidate.Count - 1) : candidate);
            }

            return new RunState(WithStamina(smith, smith.SmeltEnergyCost), candidates, stock);
        }

        /// <summary>Stamina minus the smith's refine cost, stock changed by the formula (inputs out, outputs in).</summary>
        public RunState Apply(RefineAction action)
        {
            SmithSnapshot smith = FindSmith(action.HeroId);
            RefineFormulaSnapshot formula = smith.RefineFormulas.FirstOrDefault(f => f.FormulaIndex == action.FormulaIndex);
            if (formula == null)
            {
                throw new InvalidOperationException("RunState: hero '" + action.HeroId + "' has no refine formula " + action.FormulaIndex + ".");
            }

            MaterialStock stock = Stock.Clone();
            stock.Apply(formula);
            RequireNonNegative(stock, "refine formula " + action.FormulaIndex + " of '" + action.HeroId + "'");
            return new RunState(WithStamina(smith, smith.RefineEnergyCost), Candidates, stock);
        }

        /// <summary>A smelt plan in execution order: its charcoal refines first, then its smelts.</summary>
        public RunState Apply(SmeltPlan plan)
        {
            RunState state = this;
            foreach (RefineAction action in plan.CharcoalActions)
            {
                state = state.Apply(action);
            }

            foreach (SmeltAction action in plan.Actions)
            {
                state = state.Apply(action);
            }

            return state;
        }

        public RunState Apply(RefinePlan plan)
        {
            RunState state = this;
            foreach (RefineAction action in plan.Actions)
            {
                state = state.Apply(action);
            }

            return state;
        }

        private SmithSnapshot FindSmith(string heroId)
        {
            SmithSnapshot smith = Smiths.FirstOrDefault(s => s.HeroId == heroId);
            if (smith == null)
            {
                throw new InvalidOperationException("RunState: unknown smith '" + heroId + "'.");
            }

            return smith;
        }

        private static void RequireNonNegative(MaterialStock stock, string what)
        {
            for (int material = 0; material < 9; material++)
            {
                if (stock.Get(material) < 0)
                {
                    throw new InvalidOperationException("RunState: " + what + " would take material " + material + " below 0.");
                }
            }
        }

        // Returns the smiths with only this smith's stamina reduced by cost; the others are shared.
        private IReadOnlyList<SmithSnapshot> WithStamina(SmithSnapshot smith, int cost)
        {
            if (cost > smith.Stamina)
            {
                throw new InvalidOperationException("RunState: '" + smith.HeroId + "' has " + smith.Stamina + " stamina, action costs " + cost + ".");
            }

            return Smiths.Select(s => s == smith ? s.AfterSpending(cost) : s).ToList();
        }

        private static SmeltCandidate WithCount(SmeltCandidate c, int count)
        {
            var output = new int[c.Output.Count];
            for (int i = 0; i < output.Length; i++)
            {
                output[i] = c.Output[i];
            }

            return new SmeltCandidate(c.ItemId, c.Name, count, c.IsLocked, c.Value, c.TemplateId,
                c.TemplateHasUnopenedParts, c.StackKey, output, c.IsPlayerCrafted, c.Quality, c.IsNotMerchandise);
        }
    }
}
