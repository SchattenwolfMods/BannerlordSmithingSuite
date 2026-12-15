using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Turns a snapshot of smiths and a starting material stock into an ordered
    /// <see cref="RefinePlan"/>. Pure arithmetic over the snapshot - no engine types, no I/O.
    /// Mirrors what the connector will later execute one <c>DoRefinement</c> call at a time.
    ///
    /// Action-major (SPEC-SLICE7 B): every step decides WHAT to refine next and THEN which smith
    /// does it best, instead of letting each smith in roster order do whatever it can. Formulas are
    /// per hero and perk-gated (CharcoalMaker 3 charcoal instead of 1, IronMaker 3 Iron1 instead
    /// of 2), so the smith-major walk let whoever came first in the roster make the charcoal even
    /// when another smith would have made three times as much from the same wood.
    /// </summary>
    public static class RefinePlanner
    {
        /// <param name="floors">
        /// Minimum stock per material that planning must never go below; null means no floors
        /// (fully aggressive, per Slice 2's default policy).
        /// </param>
        public static RefinePlan Plan(IReadOnlyList<SmithSnapshot> smiths, MaterialStock stock, MaterialStock floors)
        {
            var smithList = (smiths ?? new SmithSnapshot[0]).ToList();
            var freeStamina = smithList.Select(smith => smith.Stamina).ToArray();
            var actions = new List<RefineAction>();

            // Simulate on a clone - the caller's stock must never be mutated by planning.
            var workingStock = (stock ?? new MaterialStock()).Clone();

            // Termination: every planned action (iron or charcoal) spends a positive refine cost
            // (CanPayRefine) from finite stamina, so this loop runs at most
            // sum(Stamina / RefineEnergyCost) times. That bound - not a stock-based guard - is what
            // makes it safe: the iron tier chain (Iron1 -> Iron2 -> Iron3 + Iron1) is a material
            // cycle, so a loop that only stopped when no formula applied could otherwise spin
            // forever feeding itself back a fresh Iron1 every pass.
            while (TryPlanNextStep(smithList, freeStamina, workingStock, floors, actions))
            {
                // Each call has planned (and simulated) exactly one action.
            }

            return new RefinePlan(actions);
        }

        /// <summary>
        /// Plans one action (iron or just-in-time charcoal) and returns true, or returns false when
        /// nothing is left to do. Spec B: the best iron action of the highest tier whose non-charcoal
        /// inputs are present; if charcoal is short, one charcoal batch for it. Only when no
        /// producer can serve that tier is the next lower tier tried (spec B step 3 stops only when
        /// NO iron action can get its charcoal) - so e.g. a SteelMaker3 smith whose only charcoal
        /// would come from its own last refine does not block ore refining by everyone else.
        /// </summary>
        private static bool TryPlanNextStep(
            IReadOnlyList<SmithSnapshot> smiths,
            int[] freeStamina,
            MaterialStock stock,
            MaterialStock floors,
            List<RefineAction> actions)
        {
            foreach (var tier in IronTiersDescending(smiths, freeStamina, stock, floors))
            {
                RefineRouting.Option iron;
                RefineRoutingReason ironReason;

                // Never empty: the tier came from these very options.
                RefineRouting.TryChoose(IronOptions(smiths, freeStamina, stock, floors, tier), out iron, out ironReason);

                if (stock.CanApply(iron.Formula, floors))
                {
                    Commit(iron, ironReason, freeStamina, stock, actions);
                    return true;
                }

                // The iron action lacks only charcoal: make one batch just in time; the next step
                // picks again (it sees the new charcoal, and a shortfall larger than one batch
                // simply comes round again).
                RefineRouting.Option producer;
                RefineRoutingReason producerReason;
                if (TryChooseCharcoalStep(smiths, freeStamina, stock, floors, tier, out producer, out producerReason))
                {
                    Commit(producer, producerReason, freeStamina, stock, actions);
                    return true;
                }
            }

            return false;
        }

        private static void Commit(
            RefineRouting.Option option, RefineRoutingReason reason, int[] freeStamina, MaterialStock stock, List<RefineAction> actions)
        {
            actions.Add(new RefineAction(option.Smith.HeroId, option.Formula.FormulaIndex, reason));
            freeStamina[option.SmithIndex] -= option.Smith.RefineEnergyCost;
            stock.Apply(option.Formula);
        }

        /// <summary>
        /// Spec B step 2: one charcoal refine, by the best producer (yield, then cost, then roster)
        /// among those after whose refine some smith with stamina left can still run an iron action
        /// of <paramref name="tier"/> (non-charcoal inputs present) - otherwise the charcoal would
        /// be made for an action nobody can pay, and that stamina belongs to the rest smelt pass
        /// instead (D4). A better producer that fails this check does not block a worse one that
        /// passes. Charcoal is therefore never made up front: at most one batch's surplus
        /// (yield - 1) can be left when the iron work ends.
        /// </summary>
        private static bool TryChooseCharcoalStep(
            IReadOnlyList<SmithSnapshot> smiths,
            int[] freeStamina,
            MaterialStock stock,
            MaterialStock floors,
            int tier,
            out RefineRouting.Option chosen,
            out RefineRoutingReason reason)
        {
            return RefineRouting.TryChoose(
                RefineRouting.CharcoalOptions(smiths, freeStamina, stock, floors),
                producer =>
                {
                    var staminaAfter = (int[])freeStamina.Clone();
                    staminaAfter[producer.SmithIndex] -= producer.Smith.RefineEnergyCost;
                    var stockAfter = stock.Clone();
                    stockAfter.Apply(producer.Formula);
                    return IronOptions(smiths, staminaAfter, stockAfter, floors, tier).Count > 0;
                },
                out chosen,
                out reason);
        }

        /// <summary>
        /// The output tiers of every iron action some smith with stamina left could run, judged on
        /// its NON-charcoal inputs (charcoal is what step 2 can make just in time), highest first.
        /// </summary>
        private static IEnumerable<int> IronTiersDescending(
            IReadOnlyList<SmithSnapshot> smiths, int[] freeStamina, MaterialStock stock, MaterialStock floors)
        {
            var tiers = new SortedSet<int>();
            ForEachIronOption(smiths, freeStamina, stock, floors, option => tiers.Add(option.Formula.HighestOutputTier));
            return tiers.Reverse().ToList();
        }

        /// <summary>
        /// Spec B step 1: the iron actions of exactly <paramref name="tier"/> across every smith with
        /// stamina left. Tier is decided before routing - lower-tier options are not equivalent - and
        /// <see cref="RefineRouting.TryChoose(List{RefineRouting.Option}, out RefineRouting.Option, out RefineRoutingReason)"/>
        /// then applies the shared routing rule: higher primary output count (IronMaker), lower
        /// refine cost (PracticalRefiner), roster order, formula index.
        /// </summary>
        private static List<RefineRouting.Option> IronOptions(
            IReadOnlyList<SmithSnapshot> smiths, int[] freeStamina, MaterialStock stock, MaterialStock floors, int tier)
        {
            var options = new List<RefineRouting.Option>();
            ForEachIronOption(smiths, freeStamina, stock, floors, option =>
            {
                if (option.Formula.HighestOutputTier == tier)
                {
                    options.Add(option);
                }
            });

            return options;
        }

        private static void ForEachIronOption(
            IReadOnlyList<SmithSnapshot> smiths, int[] freeStamina, MaterialStock stock, MaterialStock floors, Action<RefineRouting.Option> visit)
        {
            for (var i = 0; i < smiths.Count; i++)
            {
                if (!RefineRouting.CanPayRefine(smiths[i], freeStamina[i]))
                {
                    continue;
                }

                foreach (var formula in smiths[i].RefineFormulas)
                {
                    if (formula != null && formula.HighestOutputTier > 0 && HasNonCharcoalInputs(formula, stock, floors))
                    {
                        visit(new RefineRouting.Option { SmithIndex = i, Smith = smiths[i], Formula = formula, Yield = formula.OutputCount });
                    }
                }
            }
        }

        // Same stock/floor arithmetic as MaterialStock.CanApply, but skipping charcoal - the one
        // input the charcoal step can make just in time.
        private static bool HasNonCharcoalInputs(RefineFormulaSnapshot formula, MaterialStock stock, MaterialStock floors)
        {
            if (formula.Input1 != RefineRouting.Charcoal && !HasEnough(formula.Input1, formula.Input1Count, stock, floors))
            {
                return false;
            }

            if (formula.HasSecondInput && formula.Input2 != RefineRouting.Charcoal
                && !HasEnough(formula.Input2, formula.Input2Count, stock, floors))
            {
                return false;
            }

            return true;
        }

        private static bool HasEnough(int material, int requiredCount, MaterialStock stock, MaterialStock floors)
        {
            var floor = floors == null ? 0 : floors.Get(material);
            return stock.Get(material) - requiredCount >= floor;
        }
    }
}
