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
            return Plan(smiths, stock, floors, RefinePolicy.HighestTier);
        }

        /// <param name="policy">
        /// Goal, per-tier target and charcoal reserve (SPEC-SLICE15). <see cref="RefinePolicy.HighestTier"/>
        /// reproduces <see cref="Plan(IReadOnlyList{SmithSnapshot}, MaterialStock, MaterialStock)"/>.
        /// Null means the same.
        /// </param>
        public static RefinePlan Plan(
            IReadOnlyList<SmithSnapshot> smiths, MaterialStock stock, MaterialStock floors, RefinePolicy policy)
        {
            policy = policy ?? RefinePolicy.HighestTier;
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
            var step = new Step(smithList, freeStamina, workingStock, policy, floors, actions);
            while (TryPlanNextStep(step))
            {
                // Each call has planned (and simulated) exactly one action.
            }

            return new RefinePlan(actions);
        }

        /// <summary>
        /// Everything one planning pass reads and simulates. <see cref="ReserveFloors"/> holds the caller's
        /// floors plus the charcoal reserve; <see cref="TargetFloors"/> adds the per-tier target for every
        /// iron tier, so no step draws a tier below its target (SPEC-SLICE15 D5/D6).
        /// </summary>
        private sealed class Step
        {
            public readonly IReadOnlyList<SmithSnapshot> Smiths;
            public readonly int[] FreeStamina;
            public readonly MaterialStock Stock;
            public readonly RefinePolicy Policy;
            public readonly MaterialStock ReserveFloors;
            public readonly MaterialStock TargetFloors;
            public readonly List<RefineAction> Actions;

            public Step(
                IReadOnlyList<SmithSnapshot> smiths, int[] freeStamina, MaterialStock stock,
                RefinePolicy policy, MaterialStock callerFloors, List<RefineAction> actions)
            {
                Smiths = smiths;
                FreeStamina = freeStamina;
                Stock = stock;
                Policy = policy;
                ReserveFloors = Highest(callerFloors, policy.ReserveFloors());
                TargetFloors = Highest(callerFloors, policy.SurplusFloors());
                Actions = actions;
            }

            public RefineWhy CharcoalWhy => RefineWhy.Charcoal(Policy.CharcoalReserve);

            private static MaterialStock Highest(MaterialStock a, MaterialStock b)
            {
                if (a == null || b == null)
                {
                    return a ?? b;
                }

                var merged = a.Clone();
                for (var material = 0; material < MaterialNames.Count; material++)
                {
                    merged.Set(material, Math.Max(a.Get(material), b.Get(material)));
                }

                return merged;
            }
        }

        /// <summary>
        /// Plans one action and returns true, or returns false when nothing is left to do. Both goals
        /// first fill the charcoal reserve from wood (SPEC-SLICE15 D4). Highest tier then follows
        /// spec B (SPEC-SLICE7): the best iron action of the highest tier whose non-charcoal inputs
        /// are present, charcoal just in time. Balanced first raises the lowest tier below its target
        /// (<see cref="TryFillLowestTier"/>) and, when no tier can be raised, levels the surplus
        /// (<see cref="TryLevelLowestStock"/>) with every tier held at its target (surplus, D6 as changed by T-0699).
        /// </summary>
        private static bool TryPlanNextStep(Step step)
        {
            if (TryFillCharcoalReserve(step))
            {
                return true;
            }

            if (step.Policy.Goal != RefineGoal.Balanced)
            {
                return TryHighestFirst(step, step.ReserveFloors, RefineWhy.Highest);
            }

            return TryFillLowestTier(step) || TryLevelLowestStock(step) || TryHighestFirst(step, step.TargetFloors, RefineWhy.Surplus);
        }

        private static bool TryFillCharcoalReserve(Step step)
        {
            if (step.Stock.Get(RefineRouting.Charcoal) >= step.Policy.CharcoalReserve)
            {
                return false;
            }

            RefineRouting.Option producer;
            RefineRoutingReason reason;
            if (!RefineRouting.TryChoose(
                    RefineRouting.CharcoalOptions(step.Smiths, step.FreeStamina, step.Stock, step.ReserveFloors),
                    out producer,
                    out reason))
            {
                return false;
            }

            Commit(producer, reason, step.CharcoalWhy, step);
            return true;
        }

        /// <summary>
        /// Highest tier first: the best iron action of the highest tier whose non-charcoal inputs are
        /// present; if charcoal is short, one charcoal batch for it. Only when no producer can serve that
        /// tier is the next lower tier tried (spec B step 3 stops only when NO iron action can get its
        /// charcoal) - so e.g. a SteelMaker3 smith whose only charcoal would come from its own last refine
        /// does not block ore refining by everyone else.
        /// </summary>
        private static bool TryHighestFirst(Step step, MaterialStock floors, RefineWhy why)
        {
            foreach (var tier in IronTiersDescending(step.Smiths, step.FreeStamina, step.Stock, floors))
            {
                RefineRouting.Option iron;
                RefineRoutingReason ironReason;

                // Never empty: the tier came from these very options.
                RefineRouting.TryChoose(IronOptions(step.Smiths, step.FreeStamina, step.Stock, floors, tier), out iron, out ironReason);

                if (step.Stock.CanApply(iron.Formula, floors))
                {
                    Commit(iron, ironReason, why, step);
                    return true;
                }

                // The iron action lacks only charcoal: make one batch just in time; the next step
                // picks again (it sees the new charcoal, and a shortfall larger than one batch
                // simply comes round again).
                RefineRouting.Option producer;
                RefineRoutingReason producerReason;
                if (TryChooseCharcoalStep(
                        step, floors,
                        (stamina, stock) => IronOptions(step.Smiths, stamina, stock, floors, tier).Count > 0,
                        out producer, out producerReason))
                {
                    Commit(producer, producerReason, step.CharcoalWhy, step);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Balanced (SPEC-SLICE15 D5): raises the lowest iron tier whose stock is below the target; a tier
        /// that cannot be raised right now (no inputs, no wood) is skipped for the next one.
        /// </summary>
        private static bool TryFillLowestTier(Step step)
        {
            for (var tier = RefinePolicy.FirstIronTier; tier <= RefinePolicy.LastIronTier; tier++)
            {
                var have = step.Stock.Get(tier);
                var target = step.Policy.TargetFor(tier);
                if (have < target
                    && TryRaise(step, tier, new HashSet<int>(), RefineWhy.Fill(tier, have, target)))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Balanced surplus (T-0699): every tier is at its target, so the extra goes to the tier whose stock is
        /// lowest relative to its target (the plain stock count with a flat curve), not to the top tier. Tiers
        /// are tried from the lowest ratio up, ties to the lower tier; one that cannot be raised right now
        /// (no inputs, no wood) is skipped for the next, so the top tier is only raised when nothing below it can be.
        /// Every raise still keeps all tiers at their targets (<see cref="Step.TargetFloors"/>).
        /// </summary>
        private static bool TryLevelLowestStock(Step step)
        {
            var tiers = Enumerable.Range(RefinePolicy.FirstIronTier, RefinePolicy.LastIronTier - RefinePolicy.FirstIronTier + 1).ToList();
            tiers.Sort((a, b) =>
            {
                var left = (long)step.Stock.Get(a) * Math.Max(step.Policy.TargetFor(b), 1);
                var right = (long)step.Stock.Get(b) * Math.Max(step.Policy.TargetFor(a), 1);
                var byRatio = left.CompareTo(right);
                return byRatio != 0 ? byRatio : a.CompareTo(b);
            });

            foreach (var tier in tiers)
            {
                if (TryRaise(step, tier, new HashSet<int>(), RefineWhy.Surplus))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Plans one action that raises <paramref name="tier"/>: the best smith/recipe whose inputs can be
        /// paid without taking any tier below its target (charcoal made just in time), or, when an input
        /// tier is what is short, one step that raises that input tier first (recursively, down to Ore,
        /// which has no target). <paramref name="path"/> holds the tiers being raised on this chain, so a
        /// recipe cycle cannot recurse forever. The recursion plans at most one action per call; the
        /// planning loop's stamina bound is unaffected.
        /// </summary>
        private static bool TryRaise(Step step, int tier, ISet<int> path, RefineWhy why)
        {
            if (!path.Add(tier))
            {
                return false;
            }

            var floors = step.TargetFloors;
            var producers = ProducersOf(step, tier);
            var ready = producers.Where(option => HasNonCharcoalInputs(option.Formula, step.Stock, floors)).ToList();

            RefineRouting.Option iron;
            RefineRoutingReason ironReason;
            if (RefineRouting.TryChoose(ready, out iron, out ironReason))
            {
                if (step.Stock.CanApply(iron.Formula, floors))
                {
                    Commit(iron, ironReason, why, step);
                    return true;
                }

                RefineRouting.Option producer;
                RefineRoutingReason producerReason;
                if (TryChooseCharcoalStep(
                        step, floors,
                        (stamina, stock) => ProducersOf(step, tier, stamina).Any(option => HasNonCharcoalInputs(option.Formula, stock, floors)),
                        out producer, out producerReason))
                {
                    Commit(producer, producerReason, step.CharcoalWhy, step);
                    return true;
                }
            }

            // Blocked by an input tier that would fall below its target: raise that tier first.
            foreach (var option in producers.Except(ready))
            {
                foreach (var input in InputsBelowFloor(option.Formula, step.Stock, floors))
                {
                    if (input >= RefinePolicy.FirstIronTier && input <= RefinePolicy.LastIronTier
                        && TryRaise(step, input, path, why))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        /// <summary>The (smith, recipe) pairs with stamina left whose primary output is <paramref name="tier"/>.</summary>
        private static List<RefineRouting.Option> ProducersOf(Step step, int tier)
        {
            return ProducersOf(step, tier, step.FreeStamina);
        }

        private static List<RefineRouting.Option> ProducersOf(Step step, int tier, int[] freeStamina)
        {
            var options = new List<RefineRouting.Option>();
            for (var i = 0; i < step.Smiths.Count; i++)
            {
                if (!RefineRouting.CanPayRefine(step.Smiths[i], freeStamina[i]))
                {
                    continue;
                }

                foreach (var formula in step.Smiths[i].RefineFormulas)
                {
                    if (formula != null && formula.Output == tier)
                    {
                        options.Add(new RefineRouting.Option { SmithIndex = i, Smith = step.Smiths[i], Formula = formula, Yield = formula.OutputCount });
                    }
                }
            }

            return options;
        }

        private static IEnumerable<int> InputsBelowFloor(RefineFormulaSnapshot formula, MaterialStock stock, MaterialStock floors)
        {
            if (formula.Input1 != RefineRouting.Charcoal && !HasEnough(formula.Input1, formula.Input1Count, stock, floors))
            {
                yield return formula.Input1;
            }

            if (formula.HasSecondInput && formula.Input2 != RefineRouting.Charcoal
                && !HasEnough(formula.Input2, formula.Input2Count, stock, floors))
            {
                yield return formula.Input2;
            }
        }

        private static void Commit(RefineRouting.Option option, RefineRoutingReason reason, RefineWhy why, Step step)
        {
            step.Actions.Add(new RefineAction(option.Smith.HeroId, option.Formula.FormulaIndex, reason, why));
            step.FreeStamina[option.SmithIndex] -= option.Smith.RefineEnergyCost;
            step.Stock.Apply(option.Formula);
        }

        /// <summary>
        /// Spec B step 2: one charcoal refine, by the best producer (yield, then cost, then roster)
        /// among those after whose refine <paramref name="stillServes"/> holds - some smith with stamina
        /// left can still run the iron action the charcoal is made for - otherwise the charcoal would
        /// be made for an action nobody can pay, and that stamina belongs to the rest smelt pass
        /// instead (D4). A better producer that fails this check does not block a worse one that
        /// passes. Charcoal beyond the reserve is therefore never made up front: at most one batch's
        /// surplus (yield - 1) can be left when the iron work ends.
        /// </summary>
        private static bool TryChooseCharcoalStep(
            Step step,
            MaterialStock floors,
            Func<int[], MaterialStock, bool> stillServes,
            out RefineRouting.Option chosen,
            out RefineRoutingReason reason)
        {
            return RefineRouting.TryChoose(
                RefineRouting.CharcoalOptions(step.Smiths, step.FreeStamina, step.Stock, floors),
                producer =>
                {
                    var staminaAfter = (int[])step.FreeStamina.Clone();
                    staminaAfter[producer.SmithIndex] -= producer.Smith.RefineEnergyCost;
                    var stockAfter = step.Stock.Clone();
                    stockAfter.Apply(producer.Formula);
                    return stillServes(staminaAfter, stockAfter);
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
