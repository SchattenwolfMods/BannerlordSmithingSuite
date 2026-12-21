using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Turns a snapshot of smiths, smeltable candidates and the material stock into an ordered
    /// <see cref="SmeltPlan"/>. Pure arithmetic over the snapshot - no engine types, no I/O.
    /// Mirrors what the connector will later execute one <c>DoRefinement</c>/<c>DoSmelting</c>
    /// call at a time.
    /// </summary>
    public static class SmeltPlanner
    {
        /// <param name="smiths">The smiths, with stamina already budgeted to this phase's share.</param>
        /// <param name="candidates">Every stack, guarded ones included - <see cref="SmeltGuard"/> filters here.</param>
        /// <param name="stock">
        /// The live material stock. Never mutated (the plan simulates on a clone). Null means an
        /// empty stock - i.e. no charcoal, so only candidates that need none can be planned.
        /// </param>
        /// <param name="rules">Guard rules; null means <see cref="SmeltGuardRules.Default"/>.</param>
        public static SmeltPlan Plan(
            IReadOnlyList<SmithSnapshot> smiths,
            IReadOnlyList<SmeltCandidate> candidates,
            MaterialStock stock,
            SmeltGuardRules rules)
        {
            return Plan(smiths, candidates, stock, rules, 0);
        }

        /// <param name="charcoalReserve">
        /// Charcoal no planned smelt may take the stock below (SPEC-SLICE15 D3); 0 = the old rule.
        /// </param>
        public static SmeltPlan Plan(
            IReadOnlyList<SmithSnapshot> smiths,
            IReadOnlyList<SmeltCandidate> candidates,
            MaterialStock stock,
            SmeltGuardRules rules,
            int charcoalReserve)
        {
            return Plan(smiths, candidates, stock, rules, charcoalReserve, 0);
        }

        /// <param name="hardwoodReserve">
        /// Wood no charcoal making for a smelt may take the stock below (SPEC-SLICE19); 0 = the old rule.
        /// </param>
        public static SmeltPlan Plan(
            IReadOnlyList<SmithSnapshot> smiths,
            IReadOnlyList<SmeltCandidate> candidates,
            MaterialStock stock,
            SmeltGuardRules rules,
            int charcoalReserve,
            int hardwoodReserve)
        {
            var woodFloors = hardwoodReserve > 0 ? WoodFloor(hardwoodReserve) : null;
            var smithList = (smiths ?? new SmithSnapshot[0]).ToList();

            // Free STAMINA per smith, not a smelt count: charcoal refines (paid at the refine
            // cost) and smelts (paid at the smelt cost) draw on the same budget (SPEC-SLICE7 D1),
            // so a per-action-type count could not express what is left for the other type.
            var freeStamina = smithList.Select(smith => smith.Stamina).ToArray();

            // Vanilla's DoSmelting does not check materials; this simulation is the only thing
            // standing between the plan and a negative charcoal count (SPEC-SLICE7 problem 1).
            var workingStock = (stock ?? new MaterialStock()).Clone();

            // Research points accrue per CraftingTemplate and scale with the smelted item's
            // value, so smelting an item that still advances an unfinished template is strictly
            // more useful than smelting one that cannot - that beats both roster order and
            // value. Within a class, descending value wins (more research / better materials),
            // and ItemId then StackKey are the final tie-breaks so the plan is reproducible.
            // Guarded stacks are dropped here, by the same SmeltGuard the trace uses to explain them.
            var orderedCandidates = (candidates ?? new SmeltCandidate[0])
                .Where(candidate => candidate != null
                    && candidate.Count > 0
                    && SmeltGuard.Evaluate(candidate, rules) == SmeltBlockReason.None)
                .OrderByDescending(candidate => candidate.TemplateHasUnopenedParts)
                .ThenByDescending(candidate => candidate.Value)
                .ThenBy(candidate => candidate.ItemId, StringComparer.Ordinal)
                .ThenBy(candidate => candidate.StackKey, StringComparer.Ordinal)
                .ToList();

            var actions = new List<SmeltAction>();
            var charcoalActions = new List<RefineAction>();

            // Computed once per plan, not per candidate/action: whether ANY smith in the party
            // holds the relevant perk at all. This is what lets the reason below distinguish "no
            // CuriousSmelter/PracticalSmelter anywhere in the roster" from "one exists but is
            // currently out of capacity" - a previous review found this distinction stated wrongly
            // when it was reconstructed outside the planner (Refactor B); computing it here means
            // the reason recorded on each SmeltAction IS the branch taken, by construction.
            var anyCuriousSmelterInParty = smithList.Any(smith => smith.HasCuriousSmelter);
            var anyPracticalSmelterInParty = smithList.Any(smith => smith.HasPracticalSmelter);

            foreach (var candidate in orderedCandidates)
            {
                var remaining = candidate.Count;
                var researchRelevant = candidate.TemplateHasUnopenedParts;
                var anyPerkedSmithInParty = researchRelevant ? anyCuriousSmelterInParty : anyPracticalSmelterInParty;

                // Research-relevant work prefers a CuriousSmelter (multiplies research gain);
                // bulk work prefers a PracticalSmelter (cheaper smelts -> more actions from the
                // same stamina). Neither preference may starve a smith or drop a candidate: once
                // the preferred smiths are out of stamina, assignment falls through to any smith
                // that still has some, in roster order.
                var assignmentOrder = AssignmentOrder(smithList, researchRelevant).ToList();

                while (remaining > 0)
                {
                    // Charcoal first: the smelt is only planned once the simulated stock can pay
                    // its charcoal, possibly by refining wood out of this same budget. If that is
                    // impossible this candidate stops, but later candidates still get a turn - one
                    // whose charcoal delta is >= 0 needs no charcoal at all.
                    if (!EnsureCharcoal(candidate.CharcoalDelta, charcoalReserve, woodFloors, smithList, freeStamina, ref workingStock, charcoalActions))
                    {
                        break;
                    }

                    var smithIndex = FirstSmithThatCanPaySmelt(assignmentOrder, smithList, freeStamina);
                    if (smithIndex < 0)
                    {
                        break;
                    }

                    var smith = smithList[smithIndex];
                    var isPreferredSmith = researchRelevant ? smith.HasCuriousSmelter : smith.HasPracticalSmelter;
                    var reason = DetermineReason(researchRelevant, isPreferredSmith, anyPerkedSmithInParty);

                    actions.Add(new SmeltAction(smith.HeroId, candidate.ItemId, candidate.StackKey, reason));
                    freeStamina[smithIndex] -= smith.SmeltEnergyCost;
                    workingStock.Set(RefineRouting.Charcoal, workingStock.Get(RefineRouting.Charcoal) + candidate.CharcoalDelta);
                    remaining--;
                }
            }

            return new SmeltPlan(actions, charcoalActions);
        }

        private static MaterialStock WoodFloor(int hardwoodReserve)
        {
            var floors = new MaterialStock();
            floors.Set(RefineRouting.Wood, hardwoodReserve);
            return floors;
        }

        /// <summary>
        /// Makes sure the simulated stock can pay one smelt with <paramref name="charcoalDelta"/>
        /// and still hold <paramref name="charcoalReserve"/>, planning wood -&gt; charcoal refines when it cannot. A producer is only taken if, after
        /// its refine, the shortfall can still be covered AND at least one smith can still pay the
        /// smelt - otherwise the stamina and wood would buy charcoal that this phase never uses
        /// (SPEC-SLICE7 A). Producers are tried in routing order (see <see cref="RefineRouting"/>),
        /// so the best producer failing that check does not stop a worse one that passes. Commits
        /// only once the whole shortfall is covered, so a failed attempt leaves stamina, stock and
        /// actions untouched.
        /// </summary>
        private static bool EnsureCharcoal(
            int charcoalDelta,
            int charcoalReserve,
            MaterialStock woodFloors,
            IReadOnlyList<SmithSnapshot> smiths,
            int[] freeStamina,
            ref MaterialStock stock,
            List<RefineAction> charcoalActions)
        {
            // The reserve stays untouched: a smelt that costs charcoal needs it on top (SPEC-SLICE15 D3).
            var needed = charcoalDelta < 0 ? -charcoalDelta + Math.Max(charcoalReserve, 0) : 0;
            if (stock.Get(RefineRouting.Charcoal) >= needed)
            {
                return true;
            }

            var scratchStamina = (int[])freeStamina.Clone();
            var scratchStock = stock.Clone();
            var planned = new List<RefineAction>();

            // Bounded: every iteration spends a positive refine cost from finite stamina. The
            // viability check guarantees the loop ends with the shortfall covered and a smith left
            // who can pay the smelt.
            while (scratchStock.Get(RefineRouting.Charcoal) < needed)
            {
                var options = RefineRouting.CharcoalOptions(smiths, scratchStamina, scratchStock, woodFloors);
                RefineRouting.Option producer;
                RefineRoutingReason reason;
                if (!RefineRouting.TryChoose(
                        options,
                        option => CanCoverAfter(option, needed, woodFloors, smiths, scratchStamina, scratchStock),
                        out producer,
                        out reason))
                {
                    return false;
                }

                planned.Add(new RefineAction(producer.Smith.HeroId, producer.Formula.FormulaIndex, reason, RefineWhy.Charcoal(charcoalReserve)));
                scratchStamina[producer.SmithIndex] -= producer.Smith.RefineEnergyCost;
                scratchStock.Apply(producer.Formula);
            }

            Array.Copy(scratchStamina, freeStamina, freeStamina.Length);
            stock = scratchStock;

            charcoalActions.AddRange(planned);
            return true;
        }

        /// <summary>
        /// Whether applying <paramref name="producer"/> on top of <paramref name="stamina"/> and
        /// <paramref name="stock"/> (both left untouched) can lead to <paramref name="needed"/>
        /// charcoal with a smith still able to pay the smelt. A vanilla smelt needs 1 charcoal and
        /// every producer yields at least 1, so this is normally decided after one batch. Only modded
        /// items that cost more charcoal than one batch yields need more batches; those are added
        /// greedily (best-ranked producer first) instead of searching every combination, which would
        /// grow exponentially with the number of smiths. Greedy can only answer "no" too early, never
        /// "yes" wrongly, so the charcoal rule itself stays safe.
        /// </summary>
        private static bool CanCoverAfter(
            RefineRouting.Option producer,
            int needed,
            MaterialStock woodFloors,
            IReadOnlyList<SmithSnapshot> smiths,
            int[] stamina,
            MaterialStock stock)
        {
            var staminaAfter = (int[])stamina.Clone();
            var stockAfter = stock.Clone();
            var batch = producer;

            // Bounded: every batch spends a positive refine cost from finite stamina.
            while (true)
            {
                staminaAfter[batch.SmithIndex] -= batch.Smith.RefineEnergyCost;
                stockAfter.Apply(batch.Formula);

                if (stockAfter.Get(RefineRouting.Charcoal) >= needed)
                {
                    for (var i = 0; i < smiths.Count; i++)
                    {
                        if (CanPaySmelt(smiths[i], staminaAfter[i]))
                        {
                            return true;
                        }
                    }

                    return false;
                }

                RefineRouting.Option next;
                RefineRoutingReason unusedReason;
                if (!RefineRouting.TryChoose(
                        RefineRouting.CharcoalOptions(smiths, staminaAfter, stockAfter, woodFloors), out next, out unusedReason))
                {
                    return false;
                }

                batch = next;
            }
        }

        private static int FirstSmithThatCanPaySmelt(List<int> assignmentOrder, IReadOnlyList<SmithSnapshot> smiths, int[] freeStamina)
        {
            foreach (var index in assignmentOrder)
            {
                if (CanPaySmelt(smiths[index], freeStamina[index]))
                {
                    return index;
                }
            }

            return -1;
        }

        /// <summary>
        /// Same non-positive-cost guard as <see cref="SmithSnapshot.Capacity"/>: a zero or
        /// negative smelt cost means "cannot smelt", never "smelts for free forever".
        /// </summary>
        private static bool CanPaySmelt(SmithSnapshot smith, int freeStamina)
        {
            return smith.SmeltEnergyCost > 0 && freeStamina >= smith.SmeltEnergyCost;
        }

        private static SmeltRoutingReason DetermineReason(bool researchRelevant, bool isPreferredSmith, bool anyPerkedSmithInParty)
        {
            if (isPreferredSmith)
            {
                return researchRelevant ? SmeltRoutingReason.CuriousSmelterPreferred : SmeltRoutingReason.PracticalSmelterPreferred;
            }

            return anyPerkedSmithInParty ? SmeltRoutingReason.FallbackPerkedSmithAtCapacity : SmeltRoutingReason.FallbackNoPerkedSmith;
        }

        /// <summary>
        /// Smith indices in the order a candidate of the given class should be offered to them:
        /// perk-matched smiths first (stable, roster order), then every other smith (stable,
        /// roster order) as the fallback - so capacity is never left idle and no smith is
        /// starved just because it lacks the preferred perk.
        /// </summary>
        private static IEnumerable<int> AssignmentOrder(IReadOnlyList<SmithSnapshot> smiths, bool researchRelevant)
        {
            var preferred = new List<int>();
            var fallback = new List<int>();

            for (var i = 0; i < smiths.Count; i++)
            {
                var hasPreferredPerk = researchRelevant ? smiths[i].HasCuriousSmelter : smiths[i].HasPracticalSmelter;
                if (hasPreferredPerk)
                {
                    preferred.Add(i);
                }
                else
                {
                    fallback.Add(i);
                }
            }

            return preferred.Concat(fallback);
        }
    }
}
