using System;
using SmithingSuite.Config;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// Engine glue of "Refine missing" (SPEC-SLICE17): reads the live party, plans with <see cref="DesignRefinePlanner"/>
    /// and executes through the same connector path as the auto run (<see cref="DesignRefineRun"/>), with the proof lines
    /// of SPEC-SLICE17 D6 (RUN source=design-missing, REFINE why=design, RUN-END). Never throws.
    /// </summary>
    public static class DesignMissingRunner
    {
        /// <summary>The plan for <paramref name="cost"/> (the design's total need per material) against the live party.</summary>
        public static DesignRefinePlan PlanNow(ISmithingConnector connector, MaterialStock cost)
        {
            return DesignRefinePlanner.Plan(connector.GetSmiths(), connector.GetMaterialStock(), cost, SmithingSuiteConfig.CharcoalReserve);
        }

        /// <summary>Plans again from the live state and executes. Returns true when at least one refine was performed.</summary>
        public static bool Run(ISmithingConnector connector, MaterialStock cost, ISmithingTrace trace)
        {
            RunOutcome outcome = null;
            bool started = false;
            bool failed = false;
            string note = null;
            try
            {
                if (SmithingSuiteConfig.AutomationPaused)
                {
                    // The charcoal reserve in force may not be the player's, and a refine cannot be undone.
                    ProofLog.Event("UI", "button", "smithingsuite_refine_missing", "result", "refused", "reason", "settings-paused");
                    connector.Report(new TextObject(SettingsReport.PausedRunNotice, null).ToString());
                    return false;
                }

                SmithingSuiteMcmSettings.Apply();
                string settlement = Settlement.CurrentSettlement != null && Settlement.CurrentSettlement.Name != null
                    ? Settlement.CurrentSettlement.Name.ToString()
                    : "?";
                SmithingLog.BeginRun(settlement);

                var smiths = connector.GetSmiths();
                var stock = connector.GetMaterialStock();
                DesignRefinePlan plan = DesignRefinePlanner.Plan(smiths, stock, cost, SmithingSuiteConfig.CharcoalReserve);
                if (!plan.IsComplete || plan.Actions.Count == 0)
                {
                    return false;
                }

                if (plan.ReserveUsed > 0 && !SmithingSession.DesignReserveConfirmed)
                {
                    // The player has not agreed to spend reserve charcoal (the UI asks first); never do it silently.
                    SmithingLog.Line("DesignMissingRunner: the plan uses " + plan.ReserveUsed + " reserve charcoal and was not confirmed - nothing executed");
                    ProofLog.Event("UI", "button", "smithingsuite_refine_missing", "result", "refused", "reason", "reserve-not-confirmed",
                        "reserve_used", plan.ReserveUsed.ToString());
                    connector.Report(new TextObject(
                        "{=SmithingSuite_DesignMissing_NotConfirmed}Nothing refined: this would use reserve charcoal, which was not confirmed.", null).ToString());
                    return false;
                }

                started = true;
                ProofLog.DesignRunStart(settlement, smiths, stock, plan);
                outcome = DesignRefineRun.Execute(connector, plan, trace);
                if (outcome.Executed > 0)
                {
                    connector.Report(new TextObject(
                            "{=SmithingSuite_DesignMissing_Done}Refined {COUNT} {?(COUNT > 1)}items{?}item{\\?} for this design.", null)
                        .SetTextVariable("COUNT", outcome.Executed).ToString(), ReportTone.Positive);
                }
                else
                {
                    note = SmithingBehavior.RefusedRunMessage(outcome);
                    connector.Report(note);
                }

                return outcome.Executed > 0;
            }
            catch (Exception ex)
            {
                SmithingLog.Error("DesignMissingRunner: run failed with an unexpected exception - " + ex);
                failed = true;
                note = SmithingBehavior.RunFailedMessage();
                connector.Report(note);
                return false;
            }
            finally
            {
                if (started)
                {
                    ProofLog.RunEnd(outcome, ProofFormat.RunEndReason(outcome, failed, false), note, connector);
                }

                SmithingLog.EndRun();
            }
        }
    }
}
