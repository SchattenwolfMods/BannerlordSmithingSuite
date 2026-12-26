using System.Collections.Generic;
using System.Linq;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// The three-phase run orchestration: a budgeted SMELT phase, a REFINE phase against a FRESH
    /// post-smelt snapshot, and a REST SMELT phase that spends whatever stamina refining left
    /// (SPEC-SLICE7 C), then a report of what happened. Moved here (Refactor A, out of
    /// SmithingBehavior, which the test project cannot compile) so the one bug this mod actually
    /// shipped in-game - smelting spending all stamina and leaving refining nothing, because the
    /// composition of two individually-correct planners was wrong - can never regress silently
    /// again; see SmithingRunTests for the tests this makes possible.
    ///
    /// Since Slice 8 a run is two steps: <see cref="Preview"/> plans all three phases against
    /// SIMULATED state (no action executed), <see cref="Execute(ISmithingConnector, RunPreview, ISmithingTrace)"/>
    /// replays exactly that plan. The one-click path is just both in a row, so a window can never
    /// show a plan the menu option would not run (SPEC-SLICE8 D3).
    ///
    /// Pure orchestration over <see cref="ISmithingConnector"/> and the engine-free planners - no
    /// engine types, no TextObject, no SmithingLog. Every observation is reported through
    /// <see cref="ISmithingTrace"/> instead, so the caller decides how (or whether) to log it.
    /// </summary>
    public static class SmithingRun
    {
        /// <summary>
        /// The one-click run: <see cref="Preview"/> then <see cref="Execute(ISmithingConnector, RunPreview, ISmithingTrace)"/>.
        /// If the game refused any action (the plan is replayed as shown, so a refusal leaves work
        /// undone), exactly ONE more Preview+Execute is run from the live state - the old live
        /// run re-planned after every phase and would have picked that work up. Bounded to one
        /// retry: a refusal that repeats (a deterministic one) is reported, not looped on.
        /// </summary>
        /// <param name="connector">The engine boundary (see <see cref="ISmithingConnector"/>).</param>
        /// <param name="options">
        /// Smelt share and guard rules, read from SmithingSuiteConfig by the caller and passed in,
        /// since this layer cannot reference that config type. Null means 100 % share, default rules.
        /// </param>
        /// <param name="trace">Diagnostics sink - see <see cref="ISmithingTrace"/>.</param>
        public static RunReport Execute(ISmithingConnector connector, SmithingRunOptions options, ISmithingTrace trace)
        {
            RunPreview preview = Preview(connector, options, trace);
            Execution first = Replay(connector, preview, trace, 0);
            if (first.IsStale)
            {
                // Preview and Replay read the same live state back to back, so this is only
                // reachable if something else changed the game in between; doing nothing is the
                // safe answer (D4).
                return RunReport.From(preview.Before.Smiths, new SmithSnapshot[0], new Dictionary<string, int>(), new Dictionary<string, int>());
            }

            Execution second = null;
            if (first.Planned > first.Executed)
            {
                trace.Line("Some actions were refused - planning once more from the live state.");
                RunPreview retry = Preview(connector, options, trace);
                second = Replay(connector, retry, trace, 0);
                if (second.IsStale)
                {
                    second = null;
                }
            }

            return Finish(connector, trace, first, second).Report;
        }

        /// <summary>
        /// Plans the whole run without executing anything: reads the live state once, plans SMELT
        /// on the share-budgeted state, applies it, plans REFINE on the resulting (unbudgeted)
        /// state, applies it, plans REST SMELT on that. Each later phase therefore sees the stamina
        /// and materials the earlier ones leave - the same thing the live run saw, because the
        /// planners are the same and <see cref="RunState"/> applies the same costs and outputs.
        /// </summary>
        /// <param name="excludedStacks">
        /// Stack keys (<see cref="SmeltCandidate.StackKey"/>) the player left out: no smith smelts them
        /// in either smelt phase, and the charcoal refines follow the remaining smelts. A planning
        /// input only - <see cref="RunPreview.Before"/> and the fingerprint stay unfiltered. Null = none.
        /// </param>
        public static RunPreview Preview(
            ISmithingConnector connector, SmithingRunOptions options, ISmithingTrace trace, IEnumerable<string> excludedStacks = null)
        {
            var excluded = new HashSet<string>(excludedStacks ?? new string[0]);
            options = options ?? new SmithingRunOptions(100, SmeltGuardRules.Default);

            RunState before = RunState.Read(connector);

            // SMELT. Slice 6 fix: smelting used to plan against the smith's FULL stamina and
            // consume all of it, leaving refining only the integer-division remainder. Budget the
            // planning copy down to the configured share; the state itself keeps full stamina, so
            // the REFINE phase naturally sees the untouched remainder. Charcoal refines for these
            // smelts are paid from the same share (D1).
            trace.Section("SMELT phase");
            trace.SmithPool(before.Smiths);
            SmeltPlan smelt = PlanSmelts(before, options, trace, excluded, applyShare: true);
            RunState afterSmelt = before.Apply(smelt);

            // REFINE against the post-smelt state: stamina and stock both changed by smelting.
            trace.Section("REFINE phase");
            trace.MaterialStockSnapshot("Material stock BEFORE", afterSmelt.Stock);
            trace.RefineSmithPool(afterSmelt.Smiths);

            // No caller floors (null); goal, per-tier target and charcoal reserve come from the options.
            // A pause over refining plans nothing: the reserves in the options may not be the player's.
            RefinePlan refine = options.Pause == SettingsPause.SmeltingAndRefining
                ? new RefinePlan(new RefineAction[0])
                : RefinePlanner.Plan(afterSmelt.Smiths, afterSmelt.Stock, null, options.Refine);
            trace.RefinePlanResult(refine, afterSmelt.Smiths);
            RunState afterRefine = afterSmelt.Apply(refine);
            trace.MaterialStockSnapshot("Material stock AFTER", afterRefine.Stock);

            // REST SMELT (SPEC-SLICE7 C): stamina refining could not use (no iron inputs, D4: no
            // charcoal stockpiling) would regenerate against the cap and be lost while candidates
            // wait - so smelt with all of it. Skipped when the share is 0 (that means "no smelting
            // at all") and when nobody can pay one smelt.
            trace.Section("REST SMELT phase");
            SmeltPlan rest = new SmeltPlan(new SmeltAction[0]);
            RunState after = afterRefine;
            if (options.SmeltSharePercent <= 0)
            {
                trace.Line("Skipped: smelt stamina share is 0 % (smelting is off).");
            }
            else if (!AnySmithCanPayOneSmelt(afterRefine.Smiths))
            {
                trace.Line("Skipped: no smith can pay for one smelt.");
            }
            else
            {
                trace.SmithPool(afterRefine.Smiths);
                rest = PlanSmelts(afterRefine, options, trace, excluded, applyShare: false);
                after = afterRefine.Apply(rest);
            }

            var blocked = new List<BlockedStack>();
            foreach (SmeltCandidate candidate in before.Candidates)
            {
                SmeltBlockReason reason = SmeltGuard.Evaluate(candidate, options.GuardRules);
                if (reason != SmeltBlockReason.None)
                {
                    blocked.Add(new BlockedStack(candidate, reason));
                }
            }

            return new RunPreview(smelt, refine, rest, before, after, blocked, options, excluded);
        }

        /// <summary>
        /// Replays <paramref name="preview"/> on the live game, in plan order (charcoal refines,
        /// smelts, refines, rest charcoal refines, rest smelts). First re-reads the live state: if
        /// its <see cref="RunFingerprint"/> differs from the preview's, nothing is executed and
        /// <see cref="RunOutcome.Stale"/> is returned (D4). The connector's own re-checks stay the
        /// last line of defence: an action it refuses is counted in <see cref="RunOutcome.Refused"/>,
        /// not as done.
        /// </summary>
        public static RunOutcome Execute(ISmithingConnector connector, RunPreview preview, ISmithingTrace trace)
        {
            return Execute(connector, preview, trace, 0);
        }

        private static RunOutcome Execute(ISmithingConnector connector, RunPreview preview, ISmithingTrace trace, int maxActions)
        {
            Execution execution = Replay(connector, preview, trace, maxActions);
            return execution.IsStale ? RunOutcome.Stale : Finish(connector, trace, execution, null);
        }

        /// <summary>
        /// Like <see cref="Execute(ISmithingConnector, RunPreview, ISmithingTrace)"/>, for a window
        /// that outlives the settings it planned with: if the CURRENT options differ from the ones
        /// the preview was computed with (share, value limit or refine policy changed), the plan is stale and
        /// nothing is executed.
        /// </summary>
        public static RunOutcome Execute(ISmithingConnector connector, RunPreview preview, SmithingRunOptions currentOptions, ISmithingTrace trace)
        {
            return Execute(connector, preview, currentOptions, trace, 0);
        }

        /// <summary>
        /// Like the overload above, with an action budget (smithing while waiting): the replay stops issuing
        /// actions once <paramref name="maxActions"/> have been executed (refines incl. charcoal refines, and
        /// smelts, in plan order); <c>0</c> or less = unlimited. The plan itself is not truncated, so the executed
        /// prefix keeps every floor and reserve the planner applied; <see cref="RunOutcome.CapReached"/> tells the
        /// caller that planned actions were left unissued (they are not counted as refused).
        /// </summary>
        public static RunOutcome Execute(
            ISmithingConnector connector, RunPreview preview, SmithingRunOptions currentOptions, ISmithingTrace trace, int maxActions)
        {
            currentOptions = currentOptions ?? new SmithingRunOptions(100, SmeltGuardRules.Default);
            if (currentOptions.SmeltSharePercent != preview.Options.SmeltSharePercent
                || currentOptions.Pause != preview.Options.Pause
                || currentOptions.GuardRules.MaxSmeltValue != preview.Options.GuardRules.MaxSmeltValue
                || !currentOptions.Refine.IsSameAs(preview.Options.Refine))
            {
                trace.Line("Settings changed since the preview - nothing executed.");
                return RunOutcome.Stale;
            }

            return Execute(connector, preview, trace, maxActions);
        }

        // Counts executed actions against the cap and notes when an action had to be left unissued.
        private sealed class ActionBudget
        {
            private readonly int _limit;
            public int Done;
            public int Attempts;
            public bool CapReached;

            public ActionBudget(int limit)
            {
                _limit = limit;
            }

            public bool CanIssue()
            {
                if (_limit > 0 && Done >= _limit)
                {
                    CapReached = true;
                    return false;
                }

                Attempts++;
                return true;
            }
        }

        private sealed class Execution
        {
            public bool IsStale;
            public bool CapReached;
            public int Planned;
            public int Executed;
            public IReadOnlyList<SmithSnapshot> SmithsBefore;
            public MaterialStock StockBefore;
            public readonly ProofActionLog Actions = new ProofActionLog();
            public readonly Dictionary<string, int> Smelted = new Dictionary<string, int>();
            public readonly Dictionary<string, int> Refined = new Dictionary<string, int>();
        }

        private static Execution Replay(ISmithingConnector connector, RunPreview preview, ISmithingTrace trace, int maxActions)
        {
            var execution = new Execution();
            execution.SmithsBefore = connector.GetSmiths();
            var live = new RunState(execution.SmithsBefore, connector.GetSmeltCandidates(), connector.GetMaterialStock());
            execution.StockBefore = live.Stock;
            if (RunFingerprint.Of(live) != preview.Fingerprint)
            {
                trace.Line("State changed since the preview - nothing executed.");
                execution.IsStale = true;
                return execution;
            }

            execution.Planned = preview.Smelt.CharcoalActions.Count + preview.Smelt.Actions.Count
                + preview.Refine.Actions.Count + preview.Rest.CharcoalActions.Count + preview.Rest.Actions.Count;

            trace.Section("EXECUTE");
            var names = new ActionNames(preview.Before);
            var budget = new ActionBudget(maxActions);
            try
            {
                ExecutePhase(connector, preview.Smelt, trace, preview.Before.Smiths, execution.Smelted, execution.Refined, execution.Actions, names, budget);
                MergeCounts(execution.Refined, ExecuteRefineActions(connector, preview.Refine.Actions, execution.Actions, names, budget));
                ExecutePhase(connector, preview.Rest, trace, preview.Before.Smiths, execution.Smelted, execution.Refined, execution.Actions, names, budget);
            }
            catch
            {
                // The party already changed by the actions performed so far: hand them to the trace (the proof log's
                // SMELT/REFINE lines) before the failure propagates, so the log shows what really happened.
                trace.ActionsPerformed(execution.Actions);
                throw;
            }

            execution.Executed = SumValues(execution.Smelted) + SumValues(execution.Refined);
            if (budget.CapReached)
            {
                // Actions left unissued by the cap are neither planned-and-done nor refused.
                execution.CapReached = true;
                execution.Planned = budget.Attempts;
            }

            return execution;
        }

        // Turns one or two replays into the run's single report. Screen messages, the summary and
        // the "after" snapshot happen here, once per run, so a retry cannot double them.
        private static RunOutcome Finish(ISmithingConnector connector, ISmithingTrace trace, Execution first, Execution second)
        {
            var smelted = new Dictionary<string, int>(first.Smelted);
            var refined = new Dictionary<string, int>(first.Refined);
            int planned = first.Planned;
            int executed = first.Executed;
            bool capReached = first.CapReached;
            if (second != null)
            {
                MergeCounts(smelted, second.Smelted);
                MergeCounts(refined, second.Refined);
                planned += second.Planned;
                executed += second.Executed;
            }

            // One message per kind per run (not per phase), summed over every phase - the same
            // numbers the report shows; refined includes the charcoal refines of the smelt phases.
            trace.ActionsPerformed(first.Actions);
            if (second != null)
            {
                trace.ActionsPerformed(second.Actions);
            }

            trace.SmeltedTotal(SumValues(smelted));
            trace.RefinedTotal(SumValues(refined));

            RunReport report;
            MaterialStock stockAfter = null;
            if (smelted.Count == 0 && refined.Count == 0)
            {
                // Distinct from "nothing to do": work was planned and the game refused all of it.
                trace.Line(planned > 0
                    ? "All " + planned + " planned actions were refused by the game."
                    : "Nothing to do this run.");
                // No "after" snapshot is taken on this path - RunReport.From still yields
                // NothingHappened=true and no entries from two empty count dictionaries.
                report = RunReport.From(first.SmithsBefore, new SmithSnapshot[0], smelted, refined);
            }
            else
            {
                report = RunReport.From(first.SmithsBefore, connector.GetSmiths(), smelted, refined);
                stockAfter = connector.GetMaterialStock();
                trace.RunSummary(report);
            }

            report = report.WithActionCounts(planned, planned - executed);
            return RunOutcome.Done(report, planned, executed, stockAfter == null ? null : first.StockBefore, stockAfter, capReached);
        }

        // Shared by both smelt phases, so the charcoal rule and the guards can never differ
        // between them.
        private static SmeltPlan PlanSmelts(
            RunState state, SmithingRunOptions options, ISmithingTrace trace, ISet<string> excluded, bool applyShare)
        {
            IReadOnlyList<SmithSnapshot> smiths = state.Smiths;
            if (applyShare)
            {
                smiths = ApplySmeltStaminaBudget(smiths, options.SmeltSharePercent, trace);
            }

            trace.SmeltCandidates(state.Candidates, options.GuardRules);
            trace.MaterialStockSnapshot("Material stock", state.Stock);

            // Left-out stacks are dropped before planning, so the planner's charcoal simulation only
            // sees the smelts that remain; the trace above still lists every stack.
            IReadOnlyList<SmeltCandidate> candidates = state.Candidates;
            if (excluded.Count > 0)
            {
                candidates = state.Candidates.Where(c => !excluded.Contains(c.StackKey)).ToList();
                trace.Line("Left out by the player: " + excluded.Count + " stack(s) not planned for smelting.");
            }

            SmeltPlan plan = SmeltPlanner.Plan(smiths, candidates, state.Stock, options.GuardRules, options.Refine.CharcoalReserve, options.Refine.HardwoodReserve);
            trace.SmeltPlanResult(plan, smiths, state.Candidates);
            return plan;
        }

        // Charcoal refines first: the smelts were planned against the charcoal these produce.
        // They count as refines in the report.
        private static void ExecutePhase(
            ISmithingConnector connector,
            SmeltPlan plan,
            ISmithingTrace trace,
            IReadOnlyList<SmithSnapshot> smiths,
            Dictionary<string, int> smeltedCountByHero,
            Dictionary<string, int> refinedCountByHero,
            ProofActionLog proof,
            ActionNames names,
            ActionBudget budget)
        {
            MergeCounts(refinedCountByHero, ExecuteRefineActions(connector, plan.CharcoalActions, proof, names, budget));

            Dictionary<string, int> phaseSmeltedCountByHero = ExecuteSmeltActions(connector, plan.Actions, proof, names, budget);
            trace.SmeltedTotals(phaseSmeltedCountByHero, smiths);
            MergeCounts(smeltedCountByHero, phaseSmeltedCountByHero);
        }

        private static bool AnySmithCanPayOneSmelt(IReadOnlyList<SmithSnapshot> smiths)
        {
            foreach (SmithSnapshot smith in smiths)
            {
                if (smith.Capacity > 0)
                {
                    return true;
                }
            }

            return false;
        }

        // Maps each smith to a copy whose stamina is scaled down to the configured smelt share, so
        // SmeltPlanner never sees - and therefore can never spend - the stamina reserved for
        // refining. The clamp-and-floor arithmetic itself lives in SmithSnapshot.ForSmeltShare;
        // this is just the loop-and-trace wrapper around it.
        private static IReadOnlyList<SmithSnapshot> ApplySmeltStaminaBudget(
            IReadOnlyList<SmithSnapshot> smiths, int sharePercent, ISmithingTrace trace)
        {
            trace.StaminaBudgetHeader(sharePercent);

            var budgeted = new List<SmithSnapshot>(smiths.Count);
            foreach (SmithSnapshot smith in smiths)
            {
                SmithSnapshot budgetedSmith = SmithSnapshot.ForSmeltShare(smith, sharePercent);
                trace.StaminaBudgetEntry(smith, budgetedSmith);
                budgeted.Add(budgetedSmith);
            }

            return budgeted;
        }

        private static Dictionary<string, int> ExecuteSmeltActions(
            ISmithingConnector connector, IReadOnlyList<SmeltAction> actions, ProofActionLog proof, ActionNames names, ActionBudget budget)
        {
            var smeltedCountByHero = new Dictionary<string, int>();
            foreach (SmeltAction action in actions)
            {
                if (!budget.CanIssue())
                {
                    break;
                }

                if (connector.ExecuteSmelt(action.HeroId, action.StackKey))
                {
                    budget.Done++;
                    names.RecordSmelt(proof, action);
                    Increment(smeltedCountByHero, action.HeroId, 1);
                }
            }

            return smeltedCountByHero;
        }

        private static Dictionary<string, int> ExecuteRefineActions(
            ISmithingConnector connector, IReadOnlyList<RefineAction> actions, ProofActionLog proof, ActionNames names, ActionBudget budget)
        {
            var refinedCountByHero = new Dictionary<string, int>();
            foreach (RefineAction action in actions)
            {
                if (!budget.CanIssue())
                {
                    break;
                }

                if (connector.ExecuteRefine(action.HeroId, action.FormulaIndex))
                {
                    budget.Done++;
                    names.RecordRefine(proof, action);
                    Increment(refinedCountByHero, action.HeroId, 1);
                }
            }

            return refinedCountByHero;
        }

        // Resolves hero, item and recipe names for the proof log from the state the plan was made on,
        // so no engine call is needed per action.
        private sealed class ActionNames
        {
            private readonly Dictionary<string, SmithSnapshot> _smiths = new Dictionary<string, SmithSnapshot>();
            private readonly Dictionary<string, string> _items = new Dictionary<string, string>();

            public ActionNames(RunState state)
            {
                foreach (SmithSnapshot smith in state.Smiths)
                {
                    _smiths[smith.HeroId] = smith;
                }

                foreach (SmeltCandidate candidate in state.Candidates)
                {
                    _items[candidate.StackKey] = candidate.Name;
                }
            }

            public void RecordSmelt(ProofActionLog proof, SmeltAction action)
            {
                SmithSnapshot smith;
                if (_smiths.TryGetValue(action.HeroId, out smith))
                {
                    string name;
                    proof.Add(smith, true, _items.TryGetValue(action.StackKey, out name) ? name : action.StackKey);
                }
            }

            public void RecordRefine(ProofActionLog proof, RefineAction action)
            {
                SmithSnapshot smith;
                if (_smiths.TryGetValue(action.HeroId, out smith))
                {
                    bool known = action.FormulaIndex >= 0 && action.FormulaIndex < smith.RefineFormulas.Count;
                    proof.Add(smith, false, known ? MaterialNames.Describe(smith.RefineFormulas[action.FormulaIndex]) : "?", action.Why);
                }
            }
        }

        private static void MergeCounts(Dictionary<string, int> target, Dictionary<string, int> source)
        {
            foreach (KeyValuePair<string, int> entry in source)
            {
                Increment(target, entry.Key, entry.Value);
            }
        }

        private static void Increment(Dictionary<string, int> counts, string heroId, int amount)
        {
            int countSoFar;
            counts.TryGetValue(heroId, out countSoFar);
            counts[heroId] = countSoFar + amount;
        }

        private static int SumValues(Dictionary<string, int> counts)
        {
            int total = 0;
            foreach (int value in counts.Values)
            {
                total += value;
            }

            return total;
        }
    }
}
