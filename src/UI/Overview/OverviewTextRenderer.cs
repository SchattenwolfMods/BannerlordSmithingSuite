using System.Collections.Generic;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.Localization;

namespace SmithingSuite.UI.Overview
{
    /// <summary>
    /// Every player-visible word of the Smithy overview. Like <c>AdvisorTextRenderer</c>: the
    /// engine-free layer hands over keys and numbers (<see cref="OverviewPresentation"/>), this class
    /// turns them into localisable text. The English in each <c>{=id}</c> literal is the fallback
    /// until the language XML provides the entry.
    /// </summary>
    internal static class OverviewTextRenderer
    {
        // Keys / failures already logged, so a table rebuilt on every Re-plan does not repeat the same line.
        private static readonly HashSet<string> LoggedOnce = new HashSet<string>();

        private static void LogOnce(string key, string message, bool isError)
        {
            if (!LoggedOnce.Add(key))
            {
                return;
            }

            if (isError)
            {
                SmithingLog.Error(message);
            }
            else
            {
                SmithingLog.Line(message);
            }
        }

        private static string Localized(string keyedText)
        {
            return new TextObject(keyedText, null).ToString();
        }

        public static string Title { get { return Localized("{=SmithingSuite_Overview_Title}Smithy overview"); } }

        public static string Header(string settlement, int sharePercent)
        {
            return new TextObject("{=SmithingSuite_Overview_Header}{SETTLEMENT} - smelting may use up to {SHARE}% of each smith's stamina", null)
                .SetTextVariable("SETTLEMENT", settlement)
                .SetTextVariable("SHARE", sharePercent)
                .ToString();
        }

        public static string HeaderHint { get { return Localized("{=SmithingSuite_Overview_HeaderHint}The smelt share is set in the mod settings (MCM). Refining uses the stamina left over; leftover stamina is smelted at the end."); } }

        public static string SectionSmiths { get { return Localized("{=SmithingSuite_Overview_SectionSmiths}Smiths"); } }
        public static string SectionActions { get { return Localized("{=SmithingSuite_Overview_SectionActions}Planned actions"); } }
        public static string SectionMaterials { get { return Localized("{=SmithingSuite_Overview_SectionMaterials}Materials"); } }

        public static string SectionBlocked(int count, bool expanded)
        {
            return new TextObject(expanded
                    ? "{=SmithingSuite_Overview_SectionBlockedOpen}Protected stacks ({COUNT}) - click to hide"
                    : "{=SmithingSuite_Overview_SectionBlockedClosed}Protected stacks ({COUNT}) - click to show", null)
                .SetTextVariable("COUNT", count)
                .ToString();
        }

        public static string BlockedHint { get { return Localized("{=SmithingSuite_Overview_BlockedHint}Stacks the plan will never smelt, with the reason. Change the value limit in the mod settings."); } }

        public static string ColMaterial { get { return Localized("{=SmithingSuite_Overview_ColMaterial}Material"); } }
        public static string ColBefore { get { return Localized("{=SmithingSuite_Overview_ColBefore}Before"); } }
        public static string ColAfter { get { return Localized("{=SmithingSuite_Overview_ColAfter}After"); } }
        public static string ColChange { get { return Localized("{=SmithingSuite_Overview_ColChange}Change"); } }
        public static string MaterialHint { get { return Localized("{=SmithingSuite_Overview_MaterialHint}Stock in your inventory now, and as simulated after the whole plan has run."); } }

        public static string Stamina(int now, int max, int after)
        {
            return new TextObject("{=SmithingSuite_Overview_Stamina}{NOW} / {MAX} -> {AFTER}", null)
                .SetTextVariable("NOW", now)
                .SetTextVariable("MAX", max)
                .SetTextVariable("AFTER", after)
                .ToString();
        }

        public static string StaminaHint { get { return Localized("{=SmithingSuite_Overview_StaminaHint}Smithing stamina: now / maximum -> after the plan. Click to see this smith's actions."); } }

        public static string Counts(int smelts, int refines)
        {
            return new TextObject("{=SmithingSuite_Overview_Counts}{SMELTS} {?(SMELTS > 1)}smelts{?}smelt{\\?}, {REFINES} {?(REFINES > 1)}refines{?}refine{\\?}", null)
                .SetTextVariable("SMELTS", smelts)
                .SetTextVariable("REFINES", refines)
                .ToString();
        }

        public static string PhaseHeader(OverviewPhase phase)
        {
            switch (phase)
            {
                case OverviewPhase.Smelt: return Localized("{=SmithingSuite_Overview_PhaseSmelt}1. Smelting");
                case OverviewPhase.Refine: return Localized("{=SmithingSuite_Overview_PhaseRefine}2. Refining");
                default: return Localized("{=SmithingSuite_Overview_PhaseRest}3. Smelting with leftover stamina");
            }
        }

        public static string Action(OverviewActionGroup group)
        {
            OverviewAction action = group.Action;
            if (action.VerbKey == "Smelt")
            {
                string item = QualityText(action.Target, action.Quality);
                return group.Count > 1
                    ? new TextObject("{=SmithingSuite_Overview_SmeltActionN}Smelt {ITEM} x{COUNT}", null)
                        .SetTextVariable("ITEM", item).SetTextVariable("COUNT", group.Count).ToString()
                    : new TextObject("{=SmithingSuite_Overview_SmeltAction}Smelt {ITEM}", null)
                        .SetTextVariable("ITEM", item).ToString();
            }

            if (action.Formula == null)
            {
                // The presentation looks the formula up by index and can come back empty; show the row rather than throw.
                LogOnce("formula:" + action.ReasonKey, "OverviewTextRenderer.Action: refine action without a formula snapshot", false);
                return Localized("{=SmithingSuite_Overview_RefineUnknown}Refine (details unavailable)");
            }

            string inputs = Join(Quantity(action.Formula.Input1Count, action.Formula.Input1),
                action.Formula.HasSecondInput ? Quantity(action.Formula.Input2Count, action.Formula.Input2) : null);
            string outputs = Join(Quantity(action.Formula.OutputCount, action.Formula.Output),
                action.Formula.Output2Count > 0 ? Quantity(action.Formula.Output2Count, action.Formula.Output2) : null);
            return group.Count > 1
                ? new TextObject("{=SmithingSuite_Overview_RefineActionN}Refine {INPUTS} into {OUTPUTS} x{COUNT}", null)
                    .SetTextVariable("INPUTS", inputs).SetTextVariable("OUTPUTS", outputs).SetTextVariable("COUNT", group.Count).ToString()
                : new TextObject("{=SmithingSuite_Overview_RefineAction}Refine {INPUTS} into {OUTPUTS}", null)
                    .SetTextVariable("INPUTS", inputs).SetTextVariable("OUTPUTS", outputs).ToString();
        }

        public static string Cost(int totalStamina)
        {
            return new TextObject("{=SmithingSuite_Overview_Cost}-{COST} stamina", null)
                .SetTextVariable("COST", totalStamina)
                .ToString();
        }

        public static string Stack(string name, int count, ItemQualityLevel quality)
        {
            return new TextObject("{=SmithingSuite_Overview_Stack}{ITEM} x{COUNT}", null)
                .SetTextVariable("ITEM", QualityText(name, quality))
                .SetTextVariable("COUNT", count)
                .ToString();
        }

        private static string QualityText(string item, ItemQualityLevel quality)
        {
            string word;
            switch (quality)
            {
                case ItemQualityLevel.Poor: word = Localized("{=SmithingSuite_Overview_QualityPoor}Poor"); break;
                case ItemQualityLevel.Inferior: word = Localized("{=SmithingSuite_Overview_QualityInferior}Inferior"); break;
                case ItemQualityLevel.Fine: word = Localized("{=SmithingSuite_Overview_QualityFine}Fine"); break;
                case ItemQualityLevel.Masterwork: word = Localized("{=SmithingSuite_Overview_QualityMasterwork}Masterwork"); break;
                case ItemQualityLevel.Legendary: word = Localized("{=SmithingSuite_Overview_QualityLegendary}Legendary"); break;
                default: return item;
            }

            return new TextObject("{=SmithingSuite_Overview_ItemQuality}{ITEM} ({QUALITY})", null)
                .SetTextVariable("ITEM", item)
                .SetTextVariable("QUALITY", word)
                .ToString();
        }

        private static string Quantity(int count, int material)
        {
            return new TextObject("{=SmithingSuite_Overview_Quantity}{COUNT} {NAME}", null)
                .SetTextVariable("COUNT", count)
                .SetTextVariable("NAME", MaterialName(material))
                .ToString();
        }

        private static string Join(string first, string second)
        {
            return second == null
                ? first
                : new TextObject("{=SmithingSuite_Overview_Plus}{A} + {B}", null).SetTextVariable("A", first).SetTextVariable("B", second).ToString();
        }

        /// <summary>The game's own item name for the material (so it matches the inventory), falling back to the log name.</summary>
        public static string MaterialName(int ordinal)
        {
            try
            {
                ItemObject item = Campaign.Current?.Models.SmithingModel.GetCraftingMaterialItem((CraftingMaterials)ordinal);
                if (item != null && item.Name != null)
                {
                    return item.Name.ToString();
                }
            }
            catch (System.Exception ex)
            {
                // A model that cannot answer must not break the window; the id-style name still tells the player which row it is.
                LogOnce("material:" + ordinal, "OverviewTextRenderer.MaterialName: the smithing model could not name material " + ordinal + " - " + ex, true);
            }

            return SmithingLog.MaterialName(ordinal);
        }

        public static string Reason(string reasonKey)
        {
            switch (reasonKey)
            {
                case "CuriousSmelterPreferred": return Localized("{=SmithingSuite_Overview_ReasonCurious}Curious Smelter: may open new design parts");
                case "PracticalSmelterPreferred": return Localized("{=SmithingSuite_Overview_ReasonPractical}Practical Smelter: cheaper smelts");
                case "FallbackNoPerkedSmith": return Localized("{=SmithingSuite_Overview_ReasonNoPerked}Nobody in the party has the fitting perk");
                case "FallbackPerkedSmithAtCapacity": return Localized("{=SmithingSuite_Overview_ReasonAtCapacity}Smiths with the fitting perk are out of stamina");
                case "HigherYield": return Localized("{=SmithingSuite_Overview_ReasonYield}Highest yield");
                case "LowerCost": return Localized("{=SmithingSuite_Overview_ReasonCost}Lowest stamina cost");
                case "RosterOrder": return Localized("{=SmithingSuite_Overview_ReasonRoster}Same result, first in party order");
                case "OnlyCandidate": return Localized("{=SmithingSuite_Overview_ReasonOnly}Only smith who can do it");
                case OverviewPresentation.CharcoalForSmeltingKey: return Localized("{=SmithingSuite_Overview_ReasonCharcoal}Charcoal needed for the smelts");
                default: return UnknownReason("reason", reasonKey);
            }
        }

        private static string UnknownReason(string kind, string key)
        {
            LogOnce(kind + ":" + key, "OverviewTextRenderer: unknown " + kind + " key '" + key + "'", false);
            return Localized("{=SmithingSuite_Overview_ReasonUnknown}No reason available");
        }

        public static string BlockedReason(string reasonKey)
        {
            switch (reasonKey)
            {
                case "Locked": return Localized("{=SmithingSuite_Overview_BlockLocked}Locked in the inventory");
                case "PlayerCrafted": return Localized("{=SmithingSuite_Overview_BlockCrafted}Smithed by you");
                case "QualityFineOrBetter": return Localized("{=SmithingSuite_Overview_BlockQuality}Fine quality or better");
                case "AboveValueLimit": return Localized("{=SmithingSuite_Overview_BlockValue}Above the value limit");
                default: return UnknownReason("blocked reason", reasonKey);
            }
        }

        public static string ExecuteButton { get { return Localized("{=SmithingSuite_Overview_Execute}Execute plan"); } }
        public static string ReplanButton { get { return Localized("{=SmithingSuite_Overview_Replan}Re-plan"); } }
        public static string CloseButton { get { return Localized("{=SmithingSuite_Overview_Close}Close"); } }

        public static string ExecuteHint { get { return Localized("{=SmithingSuite_Overview_ExecuteHint}Runs exactly the plan shown. If anything changed since it was made, nothing runs and the new plan is shown."); } }
        public static string ExecuteDisabledHint { get { return Localized("{=SmithingSuite_Overview_ExecuteDisabledHint}Nothing to do: nobody has the stamina or materials, or every stack is protected."); } }
        public static string ReplanHint { get { return Localized("{=SmithingSuite_Overview_ReplanHint}Reads your party and inventory again and builds a fresh plan. Executes nothing."); } }
        public static string CloseHint { get { return Localized("{=SmithingSuite_Overview_CloseHint}Close the window. Nothing is executed."); } }

        public static string ConfirmTitle { get { return Localized("{=SmithingSuite_Overview_ConfirmTitle}Execute plan"); } }

        public static string ConfirmText(int smelts, int refines)
        {
            return new TextObject("{=SmithingSuite_Overview_ConfirmText}Smelt {SMELTS} {?(SMELTS > 1)}items{?}item{\\?} and refine {REFINES} {?(REFINES > 1)}times{?}time{\\?}? Smelting cannot be undone.", null)
                .SetTextVariable("SMELTS", smelts)
                .SetTextVariable("REFINES", refines)
                .ToString();
        }

        public static string EmptyPlan { get { return Localized("{=SmithingSuite_Overview_EmptyPlan}Nothing to do right now: nobody has the stamina and materials for smithing."); } }
        public static string NoActionsForSmith { get { return Localized("{=SmithingSuite_Overview_NoActionsForSmith}This smith has nothing planned."); } }
        public static string NoBlocked { get { return Localized("{=SmithingSuite_Overview_NoBlocked}No stack is protected."); } }
        public static string NoSmiths { get { return Localized("{=SmithingSuite_Overview_NoSmiths}No smith in your party."); } }

        public static string StatusStale { get { return Localized("{=SmithingSuite_Overview_StatusStale}The situation changed - review the new plan"); } }
        public static string StatusDone { get { return Localized("{=SmithingSuite_Overview_StatusDone}Plan executed. The window shows what is left."); } }
        public static string StatusFailed { get { return Localized("{=SmithingSuite_Overview_StatusFailed}Smithing was interrupted."); } }

        public static string StatusRefused(int count)
        {
            return new TextObject("{=SmithingSuite_Overview_StatusRefused}Plan executed, but the game refused {COUNT} planned {?(COUNT > 1)}actions{?}action{\\?}. Check the inventory locks.", null)
                .SetTextVariable("COUNT", count)
                .ToString();
        }
    }
}
