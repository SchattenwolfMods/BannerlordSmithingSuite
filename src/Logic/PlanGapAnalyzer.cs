using System;
using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Logic
{
    /// <summary>What one "why is nothing planned" line says. Rendered by the UI text layer, never here.</summary>
    public enum PlanGapKind
    {
        /// <summary>No smith in the party (suppresses every other reason).</summary>
        NoSmith,

        /// <summary>Smelt: the inventory holds no weapon that can be smelted at all.</summary>
        NoSmeltableWeapon,

        /// <summary>Smelt: every stack is protected by a guard (<see cref="PlanGapReason.Count"/> stacks).</summary>
        AllStacksProtected,

        /// <summary>Smelt: every unprotected stack was left out by the player.</summary>
        AllStacksLeftOut,

        /// <summary>Smelt: the smelt share is 0 %.</summary>
        SmeltShareZero,

        /// <summary>Smelt: the smelt needs charcoal that cannot be made from the Hardwood at hand.</summary>
        SmeltNeedsCharcoal,

        /// <summary>Smelt: the smelt needs charcoal and no smith has a charcoal recipe.</summary>
        SmeltNeedsCharcoalNoRecipe,

        /// <summary>Smelt: the share-budgeted stamina of the best smith does not pay one smelt.</summary>
        SmeltBudgetTooSmall,

        /// <summary>Refine: no smith has the stamina for the cheapest refine.</summary>
        NoStaminaForRefine,

        /// <summary>Refine: no recipe has its materials; <see cref="PlanGapReason.Recipe"/> is the closest one.</summary>
        NoRefineMaterials,

        /// <summary>A phase is empty and no rule above explains it.</summary>
        NoReasonFound,

        /// <summary>A problem with the settings pauses automatic smelting and refining; no other rule matters.</summary>
        SettingsPaused,

        /// <summary>Smelt: a problem with the settings pauses automatic smelting; refining goes on.</summary>
        SmeltingPaused
    }

    /// <summary>One missing input of the closest recipe, in the units the player sees.</summary>
    public sealed class PlanGapShortfall
    {
        /// <summary>Material ordinal (see <see cref="RefineFormulaSnapshot"/>).</summary>
        public int Material { get; }

        /// <summary>Units short of the recipe's need.</summary>
        public int Missing { get; }

        /// <summary>Units in the stock now.</summary>
        public int Have { get; }

        /// <summary>Material the shortfall would be made from (Hardwood for Charcoal), or -1 when it cannot be made.</summary>
        public int MadeFromMaterial { get; }

        /// <summary>Units of <see cref="MadeFromMaterial"/> the shortfall takes.</summary>
        public int MadeFromNeed { get; }

        /// <summary>Units of <see cref="MadeFromMaterial"/> in the stock now.</summary>
        public int MadeFromHave { get; }

        public PlanGapShortfall(int material, int missing, int have, int madeFromMaterial, int madeFromNeed, int madeFromHave)
        {
            Material = material;
            Missing = missing;
            Have = have;
            MadeFromMaterial = madeFromMaterial;
            MadeFromNeed = madeFromNeed;
            MadeFromHave = madeFromHave;
        }
    }

    /// <summary>A reason as structured data: a kind plus the numbers the text needs.</summary>
    public sealed class PlanGapReason
    {
        public PlanGapKind Kind { get; }

        /// <summary>AllStacksProtected: how many stacks.</summary>
        public int Count { get; set; }

        /// <summary>SmeltNeedsCharcoal*: charcoal one smelt uses (C_need) and the stock holds (C).</summary>
        public int CharcoalNeed { get; set; }

        public int CharcoalHave { get; set; }

        /// <summary>
        /// Charcoal the run keeps in stock as a reserve (SPEC-SLICE15 D3), when it is part of the gap; 0 = none.
        /// The smelt reasons count it on top of <see cref="CharcoalNeed"/>, NoRefineMaterials has it already
        /// taken out of the stock the shortfalls are measured against.
        /// </summary>
        public int CharcoalReserve { get; set; }

        /// <summary>SmeltNeedsCharcoal: Hardwood the missing charcoal takes (H_need) and the stock holds (H).</summary>
        public int HardwoodNeed { get; set; }

        public int HardwoodHave { get; set; }

        /// <summary>
        /// Hardwood the run keeps in stock (SPEC-SLICE19), when it is part of the gap; 0 = none. <see cref="HardwoodHave"/>
        /// and the shortfalls already have it taken out: Hardwood for charcoal is what is above this reserve.
        /// </summary>
        public int HardwoodReserve { get; set; }

        /// <summary>SmeltBudgetTooSmall: the smelt share in percent.</summary>
        public int SharePercent { get; set; }

        /// <summary>SmeltBudgetTooSmall: stamina the best smith may spend on smelting (B). NoStaminaForRefine: the best smith's stamina.</summary>
        public int Available { get; set; }

        /// <summary>SmeltBudgetTooSmall: stamina one smelt needs (S, charcoal refines included). NoStaminaForRefine: the cheapest refine's cost.</summary>
        public int Needed { get; set; }

        /// <summary>NoStaminaForRefine: <see cref="Needed"/> includes the refines that make the charcoal the cheapest recipe needs first.</summary>
        public bool IncludesCharcoal { get; set; }

        /// <summary>NoRefineMaterials: the closest recipe, and what it lacks.</summary>
        public RefineFormulaSnapshot Recipe { get; set; }

        public IReadOnlyList<PlanGapShortfall> Shortfalls { get; set; } = new PlanGapShortfall[0];

        public PlanGapReason(PlanGapKind kind)
        {
            Kind = kind;
        }
    }

    /// <summary>
    /// Explains an empty phase from the preview alone (SPEC-SLICE9 D3): which rule is the gap, with the
    /// real numbers. Runs only for a phase with zero planned actions; per phase every applicable reason is
    /// collected in rule order, a reason that depends on an earlier one is suppressed, and the result is
    /// capped at <see cref="MaxLines"/>. Engine-free; the UI renders the text.
    /// </summary>
    public static class PlanGapAnalyzer
    {
        public const int MaxLines = 3;

        private const int IronOre = 0;
        private const int Wood = 7;

        /// <param name="preview">The plan to explain.</param>
        /// <param name="leftOutStacks">
        /// Stack keys the player left out; null = <see cref="RunPreview.ExcludedStacks"/> (they are the same set
        /// in the overview, but the window's own set may hold keys of stacks that are gone).
        /// </param>
        /// <param name="log">Receives one line with the preview summary when a phase is empty and no rule matched.</param>
        public static IReadOnlyList<PlanGapReason> Analyze(
            RunPreview preview, IEnumerable<string> leftOutStacks = null, Action<string> log = null)
        {
            var reasons = new List<PlanGapReason>();
            IReadOnlyList<SmithSnapshot> smiths = preview.Before.Smiths;
            if (smiths.Count == 0)
            {
                // Every other fact is moot without a smith, and one line says it for both phases.
                if (preview.IsEmpty)
                {
                    reasons.Add(new PlanGapReason(PlanGapKind.NoSmith));
                }

                return reasons;
            }

            if (preview.Options.Pause == SettingsPause.SmeltingAndRefining)
            {
                // The pause overrides every other rule: neither stock nor slider would change the plan.
                reasons.Add(new PlanGapReason(PlanGapKind.SettingsPaused));
                return reasons;
            }

            var leftOut = new HashSet<string>(leftOutStacks ?? preview.ExcludedStacks);
            // Smelts the REST phase still plans (leftover stamina) mean smelting is not the gap.
            bool smeltEmpty = preview.Smelt.Actions.Count == 0 && preview.Smelt.CharcoalActions.Count == 0
                && preview.Rest.Actions.Count == 0;
            bool refineEmpty = preview.Refine.Actions.Count == 0;

            if (smeltEmpty)
            {
                AddOrFallback(reasons, SmeltReasons(preview, leftOut), preview, "SMELT", log);
            }

            if (refineEmpty)
            {
                AddOrFallback(reasons, RefineReasons(preview), preview, "REFINE", log);
            }

            return reasons.Take(MaxLines).ToList();
        }

        private static void AddOrFallback(
            List<PlanGapReason> reasons, List<PlanGapReason> found, RunPreview preview, string phase, Action<string> log)
        {
            if (found.Count > 0)
            {
                reasons.AddRange(found);
                return;
            }

            // Only one fallback line even when both phases are unexplained, and none under a plan that has actions.
            if (preview.IsEmpty && !reasons.Any(r => r.Kind == PlanGapKind.NoReasonFound))
            {
                reasons.Add(new PlanGapReason(PlanGapKind.NoReasonFound));
            }

            if (log != null)
            {
                log("PlanGapAnalyzer: " + phase + " phase is empty and no reason matched. " + Summary(preview));
            }
        }

        /// <summary>The preview's facts on one line, for the log.</summary>
        public static string Summary(RunPreview preview)
        {
            RunState before = preview.Before;
            var smiths = string.Join(", ", before.Smiths.Select(s =>
                s.HeroId + " stamina " + s.Stamina + "/" + s.MaxStamina + " smelt " + s.SmeltEnergyCost + " refine " + s.RefineEnergyCost
                + " formulas " + s.RefineFormulas.Count));
            var stock = string.Join(" ", Enumerable.Range(0, 9).Select(m => m + "=" + before.Stock.Get(m)));
            return "smiths [" + smiths + "]; candidates " + before.Candidates.Count + ", blocked " + preview.Blocked.Count
                + ", left out " + preview.ExcludedStacks.Count + ", share " + preview.SmeltSharePercent + " %; stock " + stock;
        }

        /// <summary>
        /// True when the preview has smelt candidates that are not protected by a guard, and every one of them is left out
        /// (the <see cref="PlanGapKind.AllStacksLeftOut"/> case).
        /// </summary>
        public static bool AllOpenStacksLeftOut(RunPreview preview, ISet<string> leftOut)
        {
            var protectedKeys = new HashSet<string>(preview.Blocked.Select(b => b.Candidate.StackKey));
            List<SmeltCandidate> open = preview.Before.Candidates.Where(c => !protectedKeys.Contains(c.StackKey)).ToList();
            return open.Count > 0 && open.All(c => leftOut.Contains(c.StackKey));
        }

        // SMELT phase, rules 2-6 of D3 (rule 1 is handled by the caller).
        private static List<PlanGapReason> SmeltReasons(RunPreview preview, HashSet<string> leftOut)
        {
            var found = new List<PlanGapReason>();
            RunState before = preview.Before;
            if (preview.Options.Pause == SettingsPause.Smelting)
            {
                found.Add(new PlanGapReason(PlanGapKind.SmeltingPaused));
                return found;
            }

            if (before.Candidates.Count == 0)
            {
                found.Add(new PlanGapReason(PlanGapKind.NoSmeltableWeapon));
                return found;
            }

            var protectedKeys = new HashSet<string>(preview.Blocked.Select(b => b.Candidate.StackKey));
            List<SmeltCandidate> open = before.Candidates.Where(c => !protectedKeys.Contains(c.StackKey)).ToList();
            if (open.Count == 0)
            {
                found.Add(new PlanGapReason(PlanGapKind.AllStacksProtected) { Count = before.Candidates.Count });
                return found;
            }

            List<SmeltCandidate> planned = open.Where(c => !leftOut.Contains(c.StackKey)).ToList();
            if (planned.Count == 0)
            {
                found.Add(new PlanGapReason(PlanGapKind.AllStacksLeftOut));
                return found;
            }

            if (preview.SmeltSharePercent <= 0)
            {
                found.Add(new PlanGapReason(PlanGapKind.SmeltShareZero));
                return found;
            }

            PlanGapReason charcoalOrBudget = CharcoalOrBudget(preview, planned);
            if (charcoalOrBudget != null)
            {
                found.Add(charcoalOrBudget);
            }

            return found;
        }

        private static PlanGapReason CharcoalOrBudget(RunPreview preview, List<SmeltCandidate> planned)
        {
            RunState before = preview.Before;
            IReadOnlyList<SmithSnapshot> smiths = before.Smiths;

            // The stack that needs the least charcoal decides: if it is free, charcoal is not the gap.
            // The reserve stays untouched, so a smelt that costs charcoal needs it on top (as in SmeltPlanner.EnsureCharcoal).
            int perWeapon = planned.Min(c => c.CharcoalDelta < 0 ? -c.CharcoalDelta : 0);
            int reserve = perWeapon > 0 ? preview.Options.Refine.CharcoalReserve : 0;
            int need = perWeapon + reserve;
            int have = before.Stock.Get(RefineRouting.Charcoal);
            RefineFormulaSnapshot charcoalFormula = CheapestCharcoalFormula(smiths);

            int refinesForCharcoal = 0;
            int woodForCharcoal = 0;
            if (need > have)
            {
                if (charcoalFormula == null)
                {
                    return new PlanGapReason(PlanGapKind.SmeltNeedsCharcoalNoRecipe) { CharcoalNeed = perWeapon, CharcoalHave = have, CharcoalReserve = reserve };
                }

                refinesForCharcoal = RefinesFor(need - have, charcoalFormula);
                woodForCharcoal = refinesForCharcoal * WoodPerRefine(charcoalFormula);
                int woodReserve = preview.Options.Refine.HardwoodReserve;
                int woodHave = Math.Max(0, before.Stock.Get(Wood) - woodReserve);
                if (woodHave < woodForCharcoal)
                {
                    return new PlanGapReason(PlanGapKind.SmeltNeedsCharcoal)
                    {
                        CharcoalNeed = perWeapon,
                        CharcoalHave = have,
                        CharcoalReserve = reserve,
                        HardwoodNeed = woodForCharcoal,
                        HardwoodHave = woodHave,
                        HardwoodReserve = woodReserve
                    };
                }
            }

            // Budget: each smith's share of stamina against what one smelt costs that smith (+ the charcoal
            // refines it needs). The smith closest to affording it is named - the cheapest smelt, not the biggest budget.
            int bestBudget = 0;
            int bestNeeded = 0;
            int bestGap = int.MaxValue;
            foreach (SmithSnapshot smith in smiths)
            {
                SmithSnapshot budgeted = SmithSnapshot.ForSmeltShare(smith, preview.SmeltSharePercent);
                int budget = budgeted.Stamina;
                int needed = budgeted.StaminaNeeded(
                    smith.SmeltEnergyCost + refinesForCharcoal * smith.RefineEnergyCost, smith.SmeltEnergyCost);
                if (needed - budget < bestGap)
                {
                    bestGap = needed - budget;
                    bestBudget = budget;
                    bestNeeded = needed;
                }
            }

            if (bestGap > 0)
            {
                return new PlanGapReason(PlanGapKind.SmeltBudgetTooSmall)
                {
                    SharePercent = preview.SmeltSharePercent,
                    Available = bestBudget,
                    Needed = bestNeeded
                };
            }

            return null;
        }

        private static int OneRefineNeeds(SmithSnapshot smith)
            => smith.StaminaNeeded(smith.RefineEnergyCost, smith.RefineEnergyCost);

        // REFINE phase, rules 2-3 of D3 (rule 1 is handled by the caller), on the state smelting leaves.
        private static List<PlanGapReason> RefineReasons(RunPreview preview)
        {
            var found = new List<PlanGapReason>();
            RunState state = preview.Before.Apply(preview.Smelt);
            IReadOnlyList<SmithSnapshot> smiths = state.Smiths;

            // The reserve is not available to refining: measure every recipe against the charcoal above it.
            int reserve = preview.Options.Refine.CharcoalReserve;
            MaterialStock stock = state.Stock.Clone();
            stock.Set(RefineRouting.Charcoal, Math.Max(0, stock.Get(RefineRouting.Charcoal) - reserve));

            // Same for the Hardwood reserve: charcoal is only made from the wood above it.
            int woodReserve = preview.Options.Refine.HardwoodReserve;
            stock.Set(Wood, Math.Max(0, stock.Get(Wood) - woodReserve));

            // Only a smith who knows an iron recipe can refine: the smith closest to paying one refine is named.
            SmithSnapshot nearest = null;
            foreach (SmithSnapshot smith in smiths)
            {
                if (smith.RefineEnergyCost > 0 && smith.RefineFormulas.Any(f => f != null && f.HighestOutputTier > 0)
                    && (nearest == null || OneRefineNeeds(smith) - smith.Stamina < OneRefineNeeds(nearest) - nearest.Stamina))
                {
                    nearest = smith;
                }
            }

            RefineFormulaSnapshot charcoalFormula = CheapestCharcoalFormula(smiths);
            // The charcoal total comes first: below the vanilla floor nearly every smith "cannot pay one refine",
            // and naming only that one would understate what the recipe at hand really needs.
            PlanGapReason withCharcoal = StaminaForRefineWithCharcoal(smiths, stock, charcoalFormula);
            if (withCharcoal != null)
            {
                found.Add(withCharcoal);
            }
            else if (nearest != null && nearest.Stamina < OneRefineNeeds(nearest))
            {
                found.Add(new PlanGapReason(PlanGapKind.NoStaminaForRefine) { Available = nearest.Stamina, Needed = OneRefineNeeds(nearest) });
            }

            // An iron recipe (not the charcoal producer, which has no iron output) whose inputs are all at hand,
            // charcoal counting as at hand when the Hardwood for it is.
            bool anyRecipeHasMaterials = smiths.Any(s => s.RefineFormulas.Any(f =>
                f != null && f.HighestOutputTier > 0 && Shortfalls(f, stock, charcoalFormula).All(sf => sf.MadeFromMaterial >= 0 && sf.MadeFromNeed <= sf.MadeFromHave)));
            if (!anyRecipeHasMaterials)
            {
                PlanGapReason closest = ClosestRecipe(smiths, stock);
                if (closest != null)
                {
                    closest.CharcoalReserve = reserve;
                    closest.HardwoodReserve = woodReserve;
                    found.Add(closest);
                }
            }

            return found;
        }

        // Every iron recipe whose materials are at hand needs charcoal refined first, and no smith can pay refine + those
        // charcoal refines: the smith closest to it is named with the full total. Null when some at-hand recipe needs no
        // charcoal refine (then one refine is the whole cost and the plain stamina reason covers it).
        private static PlanGapReason StaminaForRefineWithCharcoal(
            IReadOnlyList<SmithSnapshot> smiths, MaterialStock stock, RefineFormulaSnapshot charcoalFormula)
        {
            if (charcoalFormula == null)
            {
                return null;
            }

            PlanGapReason best = null;
            int bestGap = 0;
            foreach (SmithSnapshot smith in smiths)
            {
                if (smith.RefineEnergyCost <= 0)
                {
                    continue;
                }

                foreach (RefineFormulaSnapshot formula in smith.RefineFormulas)
                {
                    if (formula == null || formula.HighestOutputTier <= 0)
                    {
                        continue;
                    }

                    List<PlanGapShortfall> shortfalls = Shortfalls(formula, stock, charcoalFormula);
                    if (!shortfalls.All(sf => sf.MadeFromMaterial >= 0 && sf.MadeFromNeed <= sf.MadeFromHave))
                    {
                        continue; // materials are not at hand
                    }

                    int refines = shortfalls.Sum(sf => RefinesFor(sf.Missing, charcoalFormula));
                    if (refines == 0)
                    {
                        return null;
                    }

                    int needed = smith.StaminaNeeded(smith.RefineEnergyCost * (1 + refines), smith.RefineEnergyCost);
                    int gap = needed - smith.Stamina;
                    if (best == null || gap < bestGap)
                    {
                        bestGap = gap;
                        best = new PlanGapReason(PlanGapKind.NoStaminaForRefine)
                        {
                            Available = smith.Stamina,
                            Needed = needed,
                            IncludesCharcoal = true
                        };
                    }
                }
            }

            return best != null && bestGap > 0 ? best : null;
        }

        // The one iron recipe with raw inputs (ore, wood, charcoal) that is the fewest input units short;
        // ties go to the higher output tier, then to the earlier smith and formula. Charcoal producers are skipped.
        private static PlanGapReason ClosestRecipe(IReadOnlyList<SmithSnapshot> smiths, MaterialStock stock)
        {
            RefineFormulaSnapshot charcoalFormula = CheapestCharcoalFormula(smiths);
            PlanGapReason best = null;
            int bestShort = 0;
            int bestTier = 0;
            foreach (SmithSnapshot smith in smiths)
            {
                foreach (RefineFormulaSnapshot formula in smith.RefineFormulas)
                {
                    if (!IsRawIronRecipe(formula))
                    {
                        continue;
                    }

                    List<PlanGapShortfall> shortfalls = Shortfalls(formula, stock, charcoalFormula);
                    int units = shortfalls.Sum(s => s.MadeFromMaterial >= 0 ? Math.Max(0, s.MadeFromNeed - s.MadeFromHave) : s.Missing);
                    int tier = formula.HighestOutputTier;
                    if (best == null || units < bestShort || (units == bestShort && tier > bestTier))
                    {
                        bestShort = units;
                        bestTier = tier;
                        best = new PlanGapReason(PlanGapKind.NoRefineMaterials) { Recipe = formula, Shortfalls = shortfalls };
                    }
                }
            }

            return best;
        }

        private static bool IsRawIronRecipe(RefineFormulaSnapshot formula)
        {
            return formula.HighestOutputTier > 0
                && !RefineRouting.ProducesCharcoal(formula)
                && IsRaw(formula.Input1)
                && (!formula.HasSecondInput || IsRaw(formula.Input2));
        }

        private static bool IsRaw(int material)
        {
            return material == IronOre || material == Wood || material == RefineRouting.Charcoal;
        }

        private static List<PlanGapShortfall> Shortfalls(RefineFormulaSnapshot formula, MaterialStock stock, RefineFormulaSnapshot charcoalFormula)
        {
            var need = new Dictionary<int, int>();
            AddNeed(need, formula.Input1, formula.Input1Count);
            if (formula.HasSecondInput)
            {
                AddNeed(need, formula.Input2, formula.Input2Count);
            }

            var result = new List<PlanGapShortfall>();
            int woodDirect;
            need.TryGetValue(Wood, out woodDirect);

            foreach (KeyValuePair<int, int> entry in need.OrderBy(e => e.Key))
            {
                int missing = Math.Max(0, entry.Value - stock.Get(entry.Key));
                if (missing == 0)
                {
                    continue;
                }

                if (entry.Key == RefineRouting.Charcoal && charcoalFormula != null)
                {
                    int woodNeed = RefinesFor(missing, charcoalFormula) * WoodPerRefine(charcoalFormula);
                    int woodHave = Math.Max(0, stock.Get(Wood) - woodDirect);
                    result.Add(new PlanGapShortfall(entry.Key, missing, stock.Get(entry.Key), Wood, woodNeed, woodHave));
                }
                else
                {
                    result.Add(new PlanGapShortfall(entry.Key, missing, stock.Get(entry.Key), -1, 0, 0));
                }
            }

            return result;
        }

        private static void AddNeed(Dictionary<int, int> need, int material, int count)
        {
            int sofar;
            need.TryGetValue(material, out sofar);
            need[material] = sofar + count;
        }

        // The charcoal recipe that needs the least Hardwood per charcoal; the first of equals.
        private static RefineFormulaSnapshot CheapestCharcoalFormula(IReadOnlyList<SmithSnapshot> smiths)
        {
            RefineFormulaSnapshot best = null;
            foreach (SmithSnapshot smith in smiths)
            {
                foreach (RefineFormulaSnapshot formula in smith.RefineFormulas)
                {
                    if (!RefineRouting.ProducesCharcoal(formula) || WoodPerRefine(formula) <= 0)
                    {
                        continue;
                    }

                    // wood/yield compared as a cross product: formula cheaper if wood * bestYield < bestWood * yield.
                    if (best == null || WoodPerRefine(formula) * RefineRouting.CharcoalYield(best)
                        < WoodPerRefine(best) * RefineRouting.CharcoalYield(formula))
                    {
                        best = formula;
                    }
                }
            }

            return best;
        }

        private static int WoodPerRefine(RefineFormulaSnapshot formula)
        {
            int wood = 0;
            if (formula.Input1 == Wood)
            {
                wood += formula.Input1Count;
            }

            if (formula.HasSecondInput && formula.Input2 == Wood)
            {
                wood += formula.Input2Count;
            }

            return wood;
        }

        private static int RefinesFor(int charcoal, RefineFormulaSnapshot charcoalFormula)
        {
            int yield = RefineRouting.CharcoalYield(charcoalFormula);
            return (charcoal + yield - 1) / yield;
        }
    }
}
