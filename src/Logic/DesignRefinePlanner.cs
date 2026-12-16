using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Plans the refine steps that cover exactly what one weapon design is missing (SPEC-SLICE17 D2-D5), built on
    /// the pieces of <see cref="RefinePlanner"/>: the same per-smith formulas, the same routing rule
    /// (<see cref="RefineRouting"/>: yield, cost, roster order) and the same <see cref="MaterialStock"/> arithmetic.
    /// Steps are made on demand: a short material is raised by one step at a time, an input that is itself short
    /// (Crude for Wrought, charcoal for either, hardwood for charcoal) is raised first, recursively. The design's
    /// own need is a floor for every input, so a step never takes away what the design uses. Charcoal may go below
    /// the reserve; <see cref="DesignRefinePlan.ReserveUsed"/> reports by how much. Bounded by stamina: every step
    /// spends a positive refine cost from finite stamina.
    /// </summary>
    public static class DesignRefinePlanner
    {
        /// <summary>Per material: how many the design needs beyond the stock. <paramref name="cost"/> holds the design's total need per material.</summary>
        public static MaterialStock Shortfall(MaterialStock cost, MaterialStock stock)
        {
            var missing = new MaterialStock();
            for (int material = 0; material < MaterialNames.Count; material++)
            {
                int gap = (cost == null ? 0 : cost.Get(material)) - (stock == null ? 0 : stock.Get(material));
                missing.Set(material, gap > 0 ? gap : 0);
            }

            return missing;
        }

        private const int IronOre = 0;
        private const int Wood = 7;
        private const int Charcoal = RefineRouting.Charcoal;

        // Raw material stock added in the "what would it take" pass, so the whole chain can be planned and the true deficit counted.
        private const int Unlimited = 1000000;

        /// <summary>
        /// The steps that cover what <paramref name="cost"/> (the design's total need per material) is missing. The charcoal
        /// reserve is kept as long as hardwood and stamina allow (SPEC-SLICE17 D3, V3): the plan is tried with the reserve
        /// as a floor first and the floor is lowered one charcoal at a time only while the plan is blocked, so the reserve
        /// is used only for what hardwood and stamina cannot cover. When the need cannot be covered at all and a raw
        /// material (iron ore, hardwood) is what is short, the whole chain is planned once more with unlimited raw material
        /// and unlimited stamina, and <see cref="DesignRefinePlan.BlockCount"/> is the deficit of the entire chain, not of its
        /// next step; <see cref="DesignRefinePlan.AlsoNoStamina"/> then says the stamina would not have sufficed either.
        /// </summary>
        public static DesignRefinePlan Plan(IReadOnlyList<SmithSnapshot> smiths, MaterialStock stock, MaterialStock cost, int charcoalReserve)
        {
            var smithList = (smiths ?? new SmithSnapshot[0]).ToList();
            var start = (stock ?? new MaterialStock()).Clone();
            var need = (cost ?? new MaterialStock()).Clone();
            int reserve = Math.Max(0, charcoalReserve);

            int lowest = need.Get(Charcoal);
            int highest = Math.Max(lowest, Math.Min(reserve, start.Get(Charcoal)));
            DesignRefinePlan plan = null;
            for (int floor = highest; floor >= lowest; floor--)
            {
                MaterialStock ignoredStock;
                plan = Attempt(smithList, start, need, floor, reserve, false, out ignoredStock);
                if (plan.IsComplete)
                {
                    return plan;
                }
            }

            if (plan.Block == DesignBlockKind.NeedsMaterial)
            {
                MaterialStock finalStock;
                DesignRefinePlan unlimited = Attempt(smithList, start, need, lowest, reserve, true, out finalStock);
                if (unlimited.IsComplete)
                {
                    int bestMaterial = -1;
                    int bestDeficit = 0;
                    foreach (int raw in new[] { IronOre, Wood })
                    {
                        int consumed = start.Get(raw) + Unlimited - finalStock.Get(raw);
                        int deficit = consumed - (start.Get(raw) - need.Get(raw));
                        if (deficit > bestDeficit)
                        {
                            bestDeficit = deficit;
                            bestMaterial = raw;
                        }
                    }

                    if (bestMaterial >= 0)
                    {
                        return new DesignRefinePlan(plan.Missing, plan.Actions, DesignBlockKind.NeedsMaterial, bestMaterial, bestDeficit, 0, reserve, start.Get(Charcoal),
                            StaminaShort(smithList, unlimited.Actions));
                    }
                }
            }

            return plan;
        }

        // True when some smith would have to spend more stamina than it has to run its share of the steps.
        private static bool StaminaShort(List<SmithSnapshot> smiths, IReadOnlyList<RefineAction> actions)
        {
            return smiths.Any(smith => actions.Count(a => a.HeroId == smith.HeroId) * smith.RefineEnergyCost > smith.Stamina);
        }

        private static DesignRefinePlan Attempt(
            List<SmithSnapshot> smithList, MaterialStock start, MaterialStock need, int charcoalFloor, int reserve, bool unlimited, out MaterialStock finalStock)
        {
            MaterialStock missing = Shortfall(need, start);
            var floors = need.Clone();
            floors.Set(Charcoal, charcoalFloor);
            var working = start.Clone();
            if (unlimited)
            {
                working.Set(IronOre, working.Get(IronOre) + Unlimited);
                working.Set(Wood, working.Get(Wood) + Unlimited);
            }

            var run = new Run
            {
                Smiths = smithList,
                FreeStamina = smithList.Select(smith => unlimited ? Unlimited : smith.Stamina).ToArray(),
                Stock = working,
                Floors = floors,
            };
            finalStock = working;

            for (int material = 0; material < MaterialNames.Count; material++)
            {
                int total = missing.Get(material);
                if (total <= 0)
                {
                    continue;
                }

                run.Why = RefineWhy.Design(material, total);
                while (run.Stock.Get(material) < need.Get(material))
                {
                    Block block;
                    if (!TryRaise(run, material, new HashSet<int>(), out block))
                    {
                        if (block.Kind == DesignBlockKind.NeedsMaterial && block.Count <= 0)
                        {
                            block.Count = need.Get(material) - run.Stock.Get(material);
                        }

                        return new DesignRefinePlan(missing, run.Actions, block.Kind, block.Material, block.Count, 0, reserve, start.Get(Charcoal));
                    }
                }
            }

            int before = start.Get(Charcoal);
            int after = run.Stock.Get(Charcoal);
            int used = Math.Max(0, Math.Min(reserve, before) - after);
            return new DesignRefinePlan(missing, run.Actions, DesignBlockKind.None, 0, 0, used, reserve, before);
        }

        private struct Block
        {
            public DesignBlockKind Kind;
            public int Material;
            public int Count;
        }

        private sealed class Run
        {
            public IReadOnlyList<SmithSnapshot> Smiths;
            public int[] FreeStamina;
            public MaterialStock Stock;
            public MaterialStock Floors;
            public RefineWhy Why;
            public readonly List<RefineAction> Actions = new List<RefineAction>();
        }

        // Plans ONE step that raises 'material' (or, when an input is short, one step that raises that input).
        private static bool TryRaise(Run run, int material, ISet<int> path, out Block block)
        {
            block = new Block { Kind = DesignBlockKind.NoStamina };
            if (!path.Add(material))
            {
                return false;
            }

            bool any = false;
            var producers = new List<RefineRouting.Option>();
            for (int i = 0; i < run.Smiths.Count; i++)
            {
                foreach (var formula in run.Smiths[i].RefineFormulas)
                {
                    int yield = YieldOf(formula, material);
                    if (formula == null || yield <= 0)
                    {
                        continue;
                    }

                    any = true;
                    if (RefineRouting.CanPayRefine(run.Smiths[i], run.FreeStamina[i]))
                    {
                        producers.Add(new RefineRouting.Option { SmithIndex = i, Smith = run.Smiths[i], Formula = formula, Yield = yield });
                    }
                }
            }

            if (!any)
            {
                // Iron ore and hardwood have no recipe; for anything else no smith knows one.
                bool raw = material == IronOre || material == Wood;
                block = new Block { Kind = raw ? DesignBlockKind.NeedsMaterial : DesignBlockKind.NoRecipe, Material = material };
                return false;
            }

            var ready = producers.Where(option => HasInputs(option.Formula, run)).ToList();
            RefineRouting.Option chosen;
            RefineRoutingReason reason;
            if (RefineRouting.TryChoose(ready, out chosen, out reason))
            {
                run.Actions.Add(new RefineAction(chosen.Smith.HeroId, chosen.Formula.FormulaIndex, reason, run.Why));
                run.FreeStamina[chosen.SmithIndex] -= chosen.Smith.RefineEnergyCost;
                run.Stock.Apply(chosen.Formula);
                return true;
            }

            bool haveBlock = false;
            var remaining = new List<RefineRouting.Option>(producers);
            while (RefineRouting.TryChoose(remaining, out chosen, out reason))
            {
                RefineRouting.Option best = chosen;
                remaining.RemoveAll(o => o.SmithIndex == best.SmithIndex && o.Formula == best.Formula);

                foreach (var input in Inputs(best.Formula))
                {
                    if (run.Stock.Get(input.Key) - input.Value >= run.Floors.Get(input.Key))
                    {
                        continue;
                    }

                    Block inner;
                    if (TryRaise(run, input.Key, path, out inner))
                    {
                        return true;
                    }

                    if (inner.Kind == DesignBlockKind.NeedsMaterial && inner.Count <= 0)
                    {
                        inner.Count = run.Floors.Get(input.Key) + input.Value - run.Stock.Get(input.Key);
                    }

                    if (!haveBlock)
                    {
                        block = inner;
                        haveBlock = true;
                    }
                }
            }

            if (!haveBlock && producers.Count > 0)
            {
                block = new Block { Kind = DesignBlockKind.NoStamina, Material = material };
            }

            return false;
        }

        private static int YieldOf(RefineFormulaSnapshot formula, int material)
        {
            if (formula == null)
            {
                return 0;
            }

            // Only recipes whose MAIN output is the material: a recipe that makes it as a by-product (Iron3 + Iron1) would
            // refine a higher tier just for that (SPEC-SLICE17 D2: refine only what the design needs).
            return formula.Output == material ? formula.OutputCount : 0;
        }

        private static IEnumerable<KeyValuePair<int, int>> Inputs(RefineFormulaSnapshot formula)
        {
            yield return new KeyValuePair<int, int>(formula.Input1, formula.Input1Count);
            if (formula.HasSecondInput)
            {
                yield return new KeyValuePair<int, int>(formula.Input2, formula.Input2Count);
            }
        }

        private static bool HasInputs(RefineFormulaSnapshot formula, Run run)
        {
            return Inputs(formula).All(input => run.Stock.Get(input.Key) - input.Value >= run.Floors.Get(input.Key));
        }
    }
}
