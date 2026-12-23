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

        public static string SmeltShare(int sharePercent)
        {
            return new TextObject("{=SmithingSuite_Overview_SmeltShare}Smelting first: {SHARE}% of stamina", null)
                .SetTextVariable("SHARE", sharePercent)
                .ToString();
        }

        public static string SmeltShareHint(int sharePercent)
        {
            return new TextObject("{=SmithingSuite_Overview_SmeltShareHint}Each smith first spends up to {SHARE}% of their stamina on smelting, then refines. Stamina left after refining goes to more smelting. Range 0-100%. 0 turns smelting off. Same setting as in the mod options.", null)
                .SetTextVariable("SHARE", sharePercent)
                .ToString();
        }

        public static string Explain { get { return Localized("{=SmithingSuite_Overview_Explain}The plan is made automatically from your party's inventory and each smith's stamina. Untick a weapon to keep it; the freed stamina goes to other work."); } }

        public static string ToggleHint { get { return Localized("{=SmithingSuite_Overview_ToggleHint}Untick to keep this weapon. It stays left out until you load or start a campaign, also for 'Smelt and refine automatically'. To protect a stack permanently, lock it in the inventory."); } }
        public static string ToggleHintLeftOut { get { return Localized("{=SmithingSuite_Overview_ToggleHintLeftOut}Tick to put this stack back into the plan. To protect a stack permanently, lock it in the inventory."); } }

        public static string SectionLeftOut(int count)
        {
            return new TextObject("{=SmithingSuite_Overview_SectionLeftOut}Left out ({COUNT})", null)
                .SetTextVariable("COUNT", count)
                .ToString();
        }

        public static string SectionSmiths { get { return Localized("{=SmithingSuite_Overview_SectionSmiths}Smiths"); } }

        public static string PlanTitle(string smith)
        {
            return new TextObject("{=SmithingSuite_Overview_PlanTitle}Plan for {SMITH}", null)
                .SetTextVariable("SMITH", smith)
                .ToString();
        }

        public static string PlanSubtitle { get { return Localized("{=SmithingSuite_Overview_PlanSubtitle}untick a weapon to keep it"); } }
        public static string PlanHint { get { return Localized("{=SmithingSuite_Overview_PlanHint}What the selected smith will do, grouped by kind, in the order each kind first runs. Untick a weapon to keep it out of the plan; the freed stamina goes to other work."); } }

        public static string PlanStamina(int used, int now)
        {
            return new TextObject("{=SmithingSuite_Overview_PlanStamina}{USED} of {NOW} stamina", null)
                .SetTextVariable("USED", used)
                .SetTextVariable("NOW", now)
                .ToString();
        }

        public static string PlanStaminaHint { get { return Localized("{=SmithingSuite_Overview_PlanStaminaHint}Smithing stamina this plan uses, out of what the selected smith has now."); } }
        public static string WholeParty { get { return Localized("{=SmithingSuite_Overview_WholeParty}whole party"); } }
        public static string WholePartyHint { get { return Localized("{=SmithingSuite_Overview_WholePartyHint}The table adds up every smith's plan: stock in your inventory now and after the whole plan. Unchanged materials are dimmed."); } }
        public static string SectionMaterials { get { return Localized("{=SmithingSuite_Overview_SectionMaterials}Effect on materials"); } }

        public static string SectionBlocked(int count)
        {
            return new TextObject("{=SmithingSuite_Overview_SectionBlocked}Protected stacks ({COUNT})", null)
                .SetTextVariable("COUNT", count)
                .ToString();
        }

        public static string BlockedShow { get { return Localized("{=SmithingSuite_Overview_BlockedShow}Show"); } }
        public static string BlockedHide { get { return Localized("{=SmithingSuite_Overview_BlockedHide}Hide"); } }
        public static string BlockedToggleHint { get { return Localized("{=SmithingSuite_Overview_BlockedToggleHint}Shows or hides the list of protected stacks."); } }

        public static string BlockedHint { get { return Localized("{=SmithingSuite_Overview_BlockedHint}Stacks the plan will never smelt, with the reason. Change the value limit, protected quality and your own weapons in the mod settings."); } }

        public static string ColMaterial { get { return Localized("{=SmithingSuite_Overview_ColMaterial}Material"); } }
        public static string ColBefore { get { return Localized("{=SmithingSuite_Overview_ColBefore}Before"); } }
        public static string ColAfter { get { return Localized("{=SmithingSuite_Overview_ColAfter}After"); } }
        public static string ColChange { get { return Localized("{=SmithingSuite_Overview_ColChange}Change"); } }
        public static string MaterialHint { get { return Localized("{=SmithingSuite_Overview_MaterialHint}Stock in your inventory now, and as simulated after the whole plan has run."); } }

        public static string Stamina(int now, int max, int after)
        {
            return new TextObject("{=SmithingSuite_Overview_Stamina}Stamina {NOW} / {MAX} -> {AFTER}", null)
                .SetTextVariable("NOW", now)
                .SetTextVariable("MAX", max)
                .SetTextVariable("AFTER", after)
                .ToString();
        }

        public static string StaminaHint(int now, int max, int after, int smelts, int refines)
        {
            return new TextObject("{=SmithingSuite_Overview_StaminaHint}Smithing stamina: now {NOW} / maximum {MAX} -> {AFTER} after this plan. Planned: {COUNTS}. Click to see this smith's actions.", null)
                .SetTextVariable("NOW", now)
                .SetTextVariable("MAX", max)
                .SetTextVariable("AFTER", after)
                .SetTextVariable("COUNTS", Counts(smelts, refines))
                .ToString();
        }

        public static string Counts(int smelts, int refines)
        {
            return new TextObject("{=SmithingSuite_Overview_Counts}{SMELTS} {?(SMELTS > 1)}smelts{?}smelt{\\?}, {REFINES} {?(REFINES > 1)}refines{?}refine{\\?}", null)
                .SetTextVariable("SMELTS", smelts)
                .SetTextVariable("REFINES", refines)
                .ToString();
        }

        /// <summary>The header of a shown phase group; <paramref name="number"/> counts only the groups shown, in display order.</summary>
        public static string PhaseHeader(OverviewPhase phase, int number)
        {
            string name;
            switch (phase)
            {
                case OverviewPhase.Smelt: name = Localized("{=SmithingSuite_Overview_PhaseSmelt}Smelting"); break;
                case OverviewPhase.Refine: name = Localized("{=SmithingSuite_Overview_PhaseRefine}Refining"); break;
                default: name = Localized("{=SmithingSuite_Overview_PhaseRest}Smelting with leftover stamina"); break;
            }

            return number + ". " + name;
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
                case "FallbackNoPerkedSmith": return Localized("{=SmithingSuite_Overview_ReasonNoPerked}Any smith - nobody has a smelting perk");
                case "FallbackPerkedSmithAtCapacity": return Localized("{=SmithingSuite_Overview_ReasonAtCapacity}Smiths with the fitting perk are out of stamina");
                case "HigherYield": return Localized("{=SmithingSuite_Overview_ReasonYield}Highest yield");
                case "LowerCost": return Localized("{=SmithingSuite_Overview_ReasonCost}Lowest stamina cost");
                case "RosterOrder": return Localized("{=SmithingSuite_Overview_ReasonRoster}Same result, first in party order");
                case "OnlyCandidate": return Localized("{=SmithingSuite_Overview_ReasonOnly}Only smith who can do it");
                case OverviewPresentation.CharcoalForSmeltingKey: return Localized("{=SmithingSuite_Overview_ReasonCharcoal}Prepares charcoal for smelting");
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
                case "NotMerchandise": return Localized("{=SmithingSuite_Overview_BlockNotMerchandise}Not sold by merchants (prize or special weapon)");
                case "ProtectedQuality": return Localized("{=SmithingSuite_Overview_BlockQuality}Protected quality (mod option)");
                case "AboveValueLimit": return Localized("{=SmithingSuite_Overview_BlockValue}Above the value limit");
                default: return UnknownReason("blocked reason", reasonKey);
            }
        }

        public static string ExecuteButton { get { return Localized("{=SmithingSuite_Overview_Execute}Smelt and refine now"); } }
        public static string ReplanButton { get { return Localized("{=SmithingSuite_Overview_Replan}Refresh"); } }
        public static string CloseButton { get { return Localized("{=SmithingSuite_Overview_Close}Close"); } }

        public static string ExecuteHint { get { return Localized("{=SmithingSuite_Overview_ExecuteHint}Runs exactly the plan shown. If anything changed since it was made, nothing runs and the new plan is shown."); } }
        public static string ExecuteDisabledHint { get { return Localized("{=SmithingSuite_Overview_ExecuteDisabledHint}Nothing to do: nobody has the stamina or materials, or every stack is protected."); } }
        public static string ReplanHint { get { return Localized("{=SmithingSuite_Overview_ReplanHint}Reads your party and inventory again and builds a fresh plan. Executes nothing."); } }
        public static string CloseHint { get { return Localized("{=SmithingSuite_Overview_CloseHint}Close the window. Nothing is executed."); } }

        public static string ConfirmTitle { get { return Localized("{=SmithingSuite_Overview_ConfirmTitle}Smelt and refine now"); } }

        public static string ConfirmText(int smelts, int refines)
        {
            return new TextObject("{=SmithingSuite_Overview_ConfirmText}Smelt {SMELTS} {?(SMELTS > 1)}items{?}item{\\?} and refine {REFINES} {?(REFINES > 1)}times{?}time{\\?}? Smelting cannot be undone.", null)
                .SetTextVariable("SMELTS", smelts)
                .SetTextVariable("REFINES", refines)
                .ToString();
        }

        public static string EmptyPlan { get { return Localized("{=SmithingSuite_Overview_EmptyPlan}Nothing to do right now."); } }
        public static string NoActionsForSmith { get { return Localized("{=SmithingSuite_Overview_NoActionsForSmith}This smith has nothing planned."); } }
        public static string NoBlocked { get { return Localized("{=SmithingSuite_Overview_NoBlocked}No stack is protected."); } }
        public static string NoSmiths { get { return Localized("{=SmithingSuite_Overview_NoSmiths}No smith in your party."); } }

        /// <summary>One "why is nothing planned" line (<see cref="PlanGapAnalyzer"/>), with the real numbers.</summary>
        public static string GapReason(PlanGapReason reason)
        {
            int charcoal = RefineRouting.Charcoal;
            switch (reason.Kind)
            {
                case PlanGapKind.NoSmith:
                    return Localized("{=SmithingSuite_Overview_Gap_NoSmith}Nothing to do: there is no smith in your party.");
                case PlanGapKind.NoSmeltableWeapon:
                    return Localized("{=SmithingSuite_Overview_Gap_NoWeapon}Nothing to smelt: no weapon that can be smelted is in your inventory.");
                case PlanGapKind.AllStacksProtected:
                    return new TextObject("{=SmithingSuite_Overview_Gap_AllProtected}Nothing to smelt: every weapon stack ({COUNT}) is protected - see Protected stacks.", null)
                        .SetTextVariable("COUNT", reason.Count).ToString();
                case PlanGapKind.AllStacksLeftOut:
                    return Localized("{=SmithingSuite_Overview_Gap_AllLeftOut}Nothing to smelt: you left out every weapon stack.");
                case PlanGapKind.SmeltShareZero:
                    return Localized("{=SmithingSuite_Overview_Gap_ShareZero}Nothing to smelt: smelting is set to 0% - move 'Smelting first' above (same setting as in the mod options).");
                case PlanGapKind.SmeltNeedsCharcoal:
                    return new TextObject("{=SmithingSuite_Overview_Gap_Charcoal}Nothing to smelt: smelting uses {NEED} {CHARCOAL} per weapon. You have {HAVE}; {CHARCOAL} is made from {WOOD_NEED} {WOOD} (you have {WOOD_HAVE}).", null)
                        .SetTextVariable("NEED", reason.CharcoalNeed)
                        .SetTextVariable("CHARCOAL", MaterialName(charcoal))
                        .SetTextVariable("HAVE", reason.CharcoalHave)
                        .SetTextVariable("WOOD_NEED", reason.HardwoodNeed)
                        .SetTextVariable("WOOD", MaterialName(Wood))
                        .SetTextVariable("WOOD_HAVE", reason.HardwoodHave).ToString() + ReserveNote(reason);
                case PlanGapKind.SmeltNeedsCharcoalNoRecipe:
                    return new TextObject("{=SmithingSuite_Overview_Gap_CharcoalNoRecipe}Nothing to smelt: smelting uses {NEED} {CHARCOAL} per weapon. You have {HAVE}, and no smith can make more.", null)
                        .SetTextVariable("NEED", reason.CharcoalNeed)
                        .SetTextVariable("CHARCOAL", MaterialName(charcoal))
                        .SetTextVariable("HAVE", reason.CharcoalHave).ToString() + ReserveNote(reason);
                case PlanGapKind.SmeltBudgetTooSmall:
                    return new TextObject("{=SmithingSuite_Overview_Gap_Budget}Nothing to smelt: smelting may use {SHARE}% of each smith's stamina; the closest smith has {BUDGET} of it, one smelt needs {NEEDED}.", null)
                        .SetTextVariable("SHARE", reason.SharePercent)
                        .SetTextVariable("BUDGET", reason.Available)
                        .SetTextVariable("NEEDED", reason.Needed).ToString();
                case PlanGapKind.NoStaminaForRefine:
                    if (reason.IncludesCharcoal)
                    {
                        return new TextObject("{=SmithingSuite_Overview_Gap_RefineStaminaCharcoal}Nothing to refine: the best smith has {STAMINA} stamina, the cheapest refine needs {COST} including the charcoal for it.", null)
                            .SetTextVariable("STAMINA", reason.Available)
                            .SetTextVariable("COST", reason.Needed).ToString();
                    }

                    return new TextObject("{=SmithingSuite_Overview_Gap_RefineStamina}Nothing to refine: no smith has the stamina - the best smith has {STAMINA}, the cheapest refine needs {COST}.", null)
                        .SetTextVariable("STAMINA", reason.Available)
                        .SetTextVariable("COST", reason.Needed).ToString();
                case PlanGapKind.NoRefineMaterials:
                    return RefineMaterialsGap(reason);
                default:
                    return Localized("{=SmithingSuite_Overview_Gap_None}No single reason found.");
            }
        }

        private const int Wood = 7;

        // " 5 Charcoal are kept as a reserve (mod options)." - only when the reserve is part of the gap;
        // the Hardwood reserve (which wins over the charcoal reserve) is named the same way.
        private static string ReserveNote(PlanGapReason reason)
        {
            string note = string.Empty;
            if (reason.CharcoalReserve > 0)
            {
                note = " " + new TextObject("{=SmithingSuite_Overview_Gap_ReserveNote}{RESERVE} {CHARCOAL} are kept as a reserve (see the mod options).", null)
                    .SetTextVariable("RESERVE", reason.CharcoalReserve)
                    .SetTextVariable("CHARCOAL", MaterialName(RefineRouting.Charcoal)).ToString();
            }

            if (reason.HardwoodReserve > 0)
            {
                note += " " + new TextObject("{=SmithingSuite_Overview_Gap_HardwoodReserveNote}{RESERVE} {WOOD} are kept as a reserve and are not made into charcoal (see the mod options).", null)
                    .SetTextVariable("RESERVE", reason.HardwoodReserve)
                    .SetTextVariable("WOOD", MaterialName(Wood)).ToString();
            }

            return note;
        }

        private static string RefineMaterialsGap(PlanGapReason reason)
        {
            RefineFormulaSnapshot formula = reason.Recipe;
            string inputs = Join(Quantity(formula.Input1Count, formula.Input1),
                formula.HasSecondInput ? Quantity(formula.Input2Count, formula.Input2) : null);
            string outputs = Join(Quantity(formula.OutputCount, formula.Output),
                formula.Output2Count > 0 ? Quantity(formula.Output2Count, formula.Output2) : null);
            string recipe = new TextObject("{=SmithingSuite_Overview_Gap_Recipe}{INPUTS} -> {OUTPUTS}", null)
                .SetTextVariable("INPUTS", inputs).SetTextVariable("OUTPUTS", outputs).ToString();

            string shortfalls = null;
            foreach (PlanGapShortfall shortfall in reason.Shortfalls)
            {
                string part = shortfall.MadeFromMaterial >= 0
                    ? new TextObject("{=SmithingSuite_Overview_Gap_ShortMade}{COUNT} {NAME} (made from {WOOD_NEED} {WOOD}, you have {WOOD_HAVE})", null)
                        .SetTextVariable("COUNT", shortfall.Missing)
                        .SetTextVariable("NAME", MaterialName(shortfall.Material))
                        .SetTextVariable("WOOD_NEED", shortfall.MadeFromNeed)
                        .SetTextVariable("WOOD", MaterialName(shortfall.MadeFromMaterial))
                        .SetTextVariable("WOOD_HAVE", shortfall.MadeFromHave).ToString()
                    : new TextObject("{=SmithingSuite_Overview_Gap_Short}{COUNT} {NAME} (you have {HAVE})", null)
                        .SetTextVariable("COUNT", shortfall.Missing)
                        .SetTextVariable("NAME", MaterialName(shortfall.Material))
                        .SetTextVariable("HAVE", shortfall.Have).ToString();
                shortfalls = shortfalls == null
                    ? part
                    : new TextObject("{=SmithingSuite_Overview_Gap_And}{A} and {B}", null)
                        .SetTextVariable("A", shortfalls).SetTextVariable("B", part).ToString();
            }

            return new TextObject("{=SmithingSuite_Overview_Gap_RefineMaterials}Nothing to refine: {RECIPE} needs {SHORTFALLS}.", null)
                .SetTextVariable("RECIPE", recipe)
                .SetTextVariable("SHORTFALLS", shortfalls ?? "")
                .ToString() + ReserveNote(reason);
        }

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
