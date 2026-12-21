using System.Collections.Generic;

namespace SmithingSuite.Logic
{
    /// <summary>
    /// Executes a <see cref="DesignRefinePlan"/> through the same connector path as the auto run (SPEC-SLICE17 D5):
    /// one <see cref="ISmithingConnector.ExecuteRefine"/> per planned step, which re-checks stamina and materials
    /// on the live game. The steps are recorded for the proof log's REFINE lines (with their
    /// <see cref="RefineWhy"/> "design need=") and the result is the usual <see cref="RunOutcome"/>.
    /// </summary>
    public static class DesignRefineRun
    {
        public static RunOutcome Execute(ISmithingConnector connector, DesignRefinePlan plan, ISmithingTrace trace)
        {
            IReadOnlyList<SmithSnapshot> smithsBefore = connector.GetSmiths();
            MaterialStock stockBefore = connector.GetMaterialStock();
            var byHero = new Dictionary<string, SmithSnapshot>();
            foreach (SmithSnapshot smith in smithsBefore)
            {
                byHero[smith.HeroId] = smith;
            }

            var log = new ProofActionLog();
            var refined = new Dictionary<string, int>();
            int executed = 0;
            try
            {
                foreach (RefineAction action in plan.Actions)
                {
                    if (!connector.ExecuteRefine(action.HeroId, action.FormulaIndex))
                    {
                        continue;
                    }

                    executed++;
                    int count;
                    refined.TryGetValue(action.HeroId, out count);
                    refined[action.HeroId] = count + 1;

                    SmithSnapshot smith;
                    if (byHero.TryGetValue(action.HeroId, out smith))
                    {
                        bool known = action.FormulaIndex >= 0 && action.FormulaIndex < smith.RefineFormulas.Count;
                        log.Add(smith, false, known ? MaterialNames.Describe(smith.RefineFormulas[action.FormulaIndex]) : "?", action.Why);
                    }
                }
            }
            finally
            {
                if (log.Groups.Count > 0)
                {
                    trace.ActionsPerformed(log);
                }
            }

            int planned = plan.Actions.Count;
            if (executed == 0)
            {
                RunReport none = RunReport.From(smithsBefore, new SmithSnapshot[0], new Dictionary<string, int>(), new Dictionary<string, int>());
                return RunOutcome.Done(none.WithActionCounts(planned, planned), planned, 0);
            }

            RunReport report = RunReport.From(smithsBefore, connector.GetSmiths(), new Dictionary<string, int>(), refined);
            return RunOutcome.Done(report.WithActionCounts(planned, planned - executed), planned, executed, stockBefore, connector.GetMaterialStock());
        }
    }
}
