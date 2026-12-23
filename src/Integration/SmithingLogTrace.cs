using System.Collections.Generic;
using SmithingSuite.Logic;
using TaleWorlds.Localization;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// The <see cref="SmithingLog"/>-backed implementation of <see cref="ISmithingTrace"/>
    /// (Refactor A). Every method here started as the exact code that used to live as a private
    /// method on <see cref="SmithingBehavior"/>, just moved; Slice 7 extended the candidate and plan
    /// lines (block reasons, charcoal refines, refine routing reasons). Formatting and
    /// the <see cref="SmithingLog.IsVerbose"/> gate both live here (not in
    /// <see cref="SmithingSuite.Logic.SmithingRun"/>) so the orchestration stays engine-free and
    /// so the "skip the expensive string building when verbose is off" property survives the move.
    /// </summary>
    public sealed class SmithingLogTrace : ISmithingTrace
    {
        // Matches MaterialStock's own slot count (IronOre=0 .. Charcoal=8) - duplicated here only
        // for the diagnostics log, which reads material counts through the public Get() accessor
        // rather than reaching into MaterialStock internals.
        private const int MaterialOrdinalCount = 9;

        public void Section(string title)
        {
            SmithingLog.Section(title);
        }

        public void Line(string message)
        {
            SmithingLog.Line(message);
        }

        public void SmeltedToScreen(int count)
        {
            if (count <= 0)
            {
                // Only reported when the run actually smelted something - the aggregate "nothing
                // to do" message already covers the case where no phase produced anything, so
                // an unconditional zero-count line here would just double up a "nothing happened"
                // toast on the common exhausted-stamina click.
                return;
            }

            SmithingLog.Screen(new TextObject(
                    "{=SmithingSuite_Smelted}Smelted {COUNT} {?(COUNT > 1)}items{?}item{\\?}.", null)
                .SetTextVariable("COUNT", count)
                .ToString());
        }

        public void RefinedToScreen(int count)
        {
            if (count <= 0)
            {
                // See SmeltedToScreen's matching guard.
                return;
            }

            SmithingLog.Screen(new TextObject(
                    "{=SmithingSuite_Refined}Refined {COUNT} {?(COUNT > 1)}items{?}item{\\?}.", null)
                .SetTextVariable("COUNT", count)
                .ToString());
        }

        public void SmithPool(IReadOnlyList<SmithSnapshot> smiths)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            SmithingLog.Line("Smith pool (" + smiths.Count + "):");
            foreach (SmithSnapshot smith in smiths)
            {
                SmithingLog.Line("  " + smith.Name + ": stamina=" + smith.Stamina + "/" + smith.MaxStamina
                    + ", smeltEnergyCost=" + smith.SmeltEnergyCost + ", capacity=" + smith.Capacity
                    + ", " + DescribePerks(smith));
            }
        }

        public void StaminaBudgetHeader(int sharePercent)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            // The configured value is logged as-is (not re-clamped here) - the clamp is Logic's
            // job (SmithSnapshot.ForSmeltShare), and each per-smith line below already shows the
            // resulting budgetedStamina/smeltCapacity, so a reader still sees the effective share.
            SmithingLog.Line("Stamina budget (smelt share=" + sharePercent + "%):");
        }

        public void StaminaBudgetEntry(SmithSnapshot fullSmith, SmithSnapshot budgetedSmith)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            SmithingLog.Line("  " + fullSmith.Name + ": fullStamina=" + fullSmith.Stamina
                + ", budgetedStamina=" + budgetedSmith.Stamina + ", smeltCapacity=" + budgetedSmith.Capacity);
        }

        // Class/value/template per candidate is what proves AC1/AC2 in the log: research
        // candidates (unopened template parts) must appear ordered before bulk ones, and within a
        // class, descending by value - see SmeltPlanner for the policy this log line verifies.
        // Blocked stacks are listed with their SmeltGuard reason (the same call the planner
        // filters with), so "why was my sword not smelted" is answered by the log itself.
        public void SmeltCandidates(IReadOnlyList<SmeltCandidate> candidates, SmeltGuardRules rules)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            int blocked = 0;
            SmithingLog.Line("Smelt candidates (" + candidates.Count + "):");
            foreach (SmeltCandidate candidate in candidates)
            {
                SmeltBlockReason reason = SmeltGuard.Evaluate(candidate, rules);
                string blockNote = reason == SmeltBlockReason.None ? "" : " [BLOCKED: " + reason + "]";
                if (reason != SmeltBlockReason.None)
                {
                    blocked++;
                }

                // The stack key only differs from the item id for a stack with a modifier - shown
                // then, because it is the key ExecuteSmelt's log lines name.
                string stackNote = candidate.StackKey == candidate.ItemId ? "" : ", stack=" + candidate.StackKey;
                SmithingLog.Line("  " + candidate.Name + " x" + candidate.Count + blockNote
                    + " [" + CandidateClass(candidate) + ", value=" + candidate.Value
                    + ", template=" + candidate.TemplateId + ", quality=" + candidate.Quality
                    + ", charcoal=" + candidate.CharcoalDelta + stackNote + "]");
            }

            SmeltGuardRules effective = rules ?? SmeltGuardRules.Default;
            int limit = effective.MaxSmeltValue;
            SmithingLog.Line("Blocked stacks: " + blocked + " of " + candidates.Count
                + " (value limit " + (limit > 0 ? limit.ToString() : "off")
                + ", protect quality " + effective.ProtectFromQuality
                + ", keep crafted " + ProofFormat.OnOff(effective.KeepPlayerCrafted) + ")");
        }

        public void SmeltPlanResult(SmeltPlan plan, IReadOnlyList<SmithSnapshot> smiths, IReadOnlyList<SmeltCandidate> candidates)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            // Listed first because they execute first: the smelts below were planned against the
            // charcoal these refines produce (SPEC-SLICE7 A).
            SmithingLog.Line("Charcoal plan: " + plan.CharcoalActions.Count + " refine(s).");
            foreach (RefineAction action in plan.CharcoalActions)
            {
                LogRefineAction(action, smiths);
            }

            SmithingLog.Line("Smelt plan: " + plan.Actions.Count + " action(s).");
            foreach (SmeltAction action in plan.Actions)
            {
                SmeltCandidate candidate = FindCandidate(candidates, action.StackKey);
                SmithingLog.Line("  " + HeroDisplayName(smiths, action.HeroId) + " -> "
                    + (candidate != null ? candidate.Name : action.StackKey)
                    + " (" + DescribeReason(action.Reason, candidate) + ")");
            }
        }

        public void SmeltedTotals(Dictionary<string, int> smeltedCountByHero, IReadOnlyList<SmithSnapshot> smiths)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            SmithingLog.Line("Smelted totals:");
            foreach (KeyValuePair<string, int> entry in smeltedCountByHero)
            {
                SmithingLog.Line("  " + HeroDisplayName(smiths, entry.Key) + ": " + entry.Value);
            }
        }

        public void RefineSmithPool(IReadOnlyList<SmithSnapshot> smiths)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            SmithingLog.Line("Smith pool (" + smiths.Count + "):");
            foreach (SmithSnapshot smith in smiths)
            {
                SmithingLog.Line("  " + smith.Name + ": stamina=" + smith.Stamina
                    + ", refineEnergyCost=" + smith.RefineEnergyCost
                    + ", refineCapacity=" + smith.RefineCapacity
                    + ", formulas=" + smith.RefineFormulas.Count
                    + ", " + DescribePerks(smith));
                LogSmithFormulas(smith);
            }
        }

        // Listing each smith's available formulas (indexed, described) is what proves perk
        // gating in the log: a smith without the SteelMaker perk simply will not have an
        // Iron3->Iron4 entry in this list.
        private static void LogSmithFormulas(SmithSnapshot smith)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            for (int i = 0; i < smith.RefineFormulas.Count; i++)
            {
                SmithingLog.Line("    [" + i + "] " + SmithingLog.Describe(smith.RefineFormulas[i]));
            }
        }

        public void MaterialStockSnapshot(string label, MaterialStock stock)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            var parts = new List<string>(MaterialOrdinalCount);
            for (int ordinal = 0; ordinal < MaterialOrdinalCount; ordinal++)
            {
                parts.Add(SmithingLog.MaterialName(ordinal) + "=" + stock.Get(ordinal));
            }

            SmithingLog.Line(label + ": " + string.Join(", ", parts));
        }

        public void RefinePlanResult(RefinePlan plan, IReadOnlyList<SmithSnapshot> smiths)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            SmithingLog.Line("Refine plan: " + plan.Actions.Count + " action(s).");
            foreach (RefineAction action in plan.Actions)
            {
                LogRefineAction(action, smiths);
            }
        }

        // Shared by the refine plan and the smelt plan's charcoal refines, so both name the
        // smith, the formula and the planner's routing reason the same way.
        private static void LogRefineAction(RefineAction action, IReadOnlyList<SmithSnapshot> smiths)
        {
            SmithingLog.Line("  " + HeroDisplayName(smiths, action.HeroId) + " -> ["
                + action.FormulaIndex + "] " + DescribeFormula(smiths, action.HeroId, action.FormulaIndex)
                + " (" + DescribeRefineReason(action.Reason) + ")");
        }

        public void ActionsPerformed(ProofActionLog actions)
        {
            ProofLog.RunActions(actions);
        }

        public void RunSummary(RunReport report)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            SmithingLog.Section("RUN SUMMARY");
            foreach (RunReportEntry entry in report.Entries)
            {
                SmithingLog.Line("  " + entry.HeroName + ": smelted=" + entry.Smelted + ", refined=" + entry.Refined
                    + ", staminaSpent=" + entry.StaminaSpent);
            }
        }

        // Shared by both the smelt- and refine-phase smith-pool log lines so a tester can see all
        // three perk flags together next to stamina/capacity, without cross-referencing.
        private static string DescribePerks(SmithSnapshot smith)
        {
            return "curiousSmelter=" + smith.HasCuriousSmelter + ", practicalSmelter=" + smith.HasPracticalSmelter
                + ", practicalRefiner=" + smith.HasPracticalRefiner;
        }

        private static string CandidateClass(SmeltCandidate candidate)
        {
            return candidate.TemplateHasUnopenedParts ? "research" : "bulk";
        }

        // Renders SmeltPlanner's own routing decision (Refactor B: the reason is data on the
        // action, not reconstructed here). The candidate's class still decides which perk name
        // ("CuriousSmelter" vs "PracticalSmelter") the fallback wording uses - that is just
        // display detail already carried by the candidate, not a re-derivation of which branch
        // the planner took.
        private static string DescribeReason(SmeltRoutingReason reason, SmeltCandidate candidate)
        {
            bool researchRelevant = candidate != null && candidate.TemplateHasUnopenedParts;

            switch (reason)
            {
                case SmeltRoutingReason.CuriousSmelterPreferred:
                    return "CuriousSmelter preferred";
                case SmeltRoutingReason.PracticalSmelterPreferred:
                    return "PracticalSmelter preferred";
                case SmeltRoutingReason.FallbackNoPerkedSmith:
                    return researchRelevant ? "fallback - no CuriousSmelter in party" : "fallback - no PracticalSmelter in party";
                case SmeltRoutingReason.FallbackPerkedSmithAtCapacity:
                    return researchRelevant ? "fallback - CuriousSmelter at capacity" : "fallback - PracticalSmelter at capacity";
                default:
                    return "?";
            }
        }

        // Renders RefinePlanner's/SmeltPlanner's own routing decision, recorded on the action at
        // assignment (see RefineRoutingReason for the exact definition of the runner-up).
        private static string DescribeRefineReason(RefineRoutingReason reason)
        {
            switch (reason)
            {
                case RefineRoutingReason.HigherYield:
                    return "higher yield";
                case RefineRoutingReason.LowerCost:
                    return "lower refine cost";
                case RefineRoutingReason.RosterOrder:
                    return "roster order";
                case RefineRoutingReason.OnlyCandidate:
                    return "only candidate";
                default:
                    return "?";
            }
        }

        // By stack key, not item id: a plain and a Fine stack of the same item are two candidates,
        // and only the stack key names the one the action targets.
        private static SmeltCandidate FindCandidate(IReadOnlyList<SmeltCandidate> candidates, string stackKey)
        {
            foreach (SmeltCandidate candidate in candidates)
            {
                if (candidate.StackKey == stackKey)
                {
                    return candidate;
                }
            }

            return null;
        }

        private static string HeroDisplayName(IReadOnlyList<SmithSnapshot> smiths, string heroId)
        {
            foreach (SmithSnapshot smith in smiths)
            {
                if (smith.HeroId == heroId)
                {
                    return smith.Name;
                }
            }

            return heroId;
        }

        private static string DescribeFormula(IReadOnlyList<SmithSnapshot> smiths, string heroId, int formulaIndex)
        {
            foreach (SmithSnapshot smith in smiths)
            {
                if (smith.HeroId != heroId)
                {
                    continue;
                }

                if (formulaIndex >= 0 && formulaIndex < smith.RefineFormulas.Count)
                {
                    return SmithingLog.Describe(smith.RefineFormulas[formulaIndex]);
                }
            }

            return "?";
        }
    }
}
