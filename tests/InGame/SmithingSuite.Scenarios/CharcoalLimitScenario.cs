using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-4 (SPEC-SLICE7 AC10): smelting obeys vanilla's charcoal rule. (a) With no wood and no
    /// charcoal, a run smelts nothing and leaves the weapons and the charcoal stock unchanged.
    /// (b) With no charcoal but a little wood, the run first refines wood into charcoal, smelts at
    /// most as many weapons as charcoal was made, and every smelt pays its charcoal - no smelt
    /// happens while the stock is empty.
    /// </summary>
    /// <remarks>
    /// Deterministic setup: every smeltable weapon and crafting material is stashed, only the main
    /// hero has stamina (at max, the others at 0), smelt share 50 % and no value limit. The weapon
    /// is the first ordinary registered weapon whose vanilla smelt output costs one charcoal and
    /// yields no wood, so all charcoal in (b) can only come from the wood put in. Expected values
    /// come from the vanilla model for that hero: the wood formula's yield (1, or 3 with
    /// CharcoalMaker) and its wood input bound the charcoal made; the weapon count is set two above
    /// that bound, so charcoal, not the weapon count, is what limits smelting; the hero's stamina is
    /// checked to cover all of it, so stamina is not the limit either. A wrapping connector reads
    /// the live charcoal before and after every executed action. Smelting yields iron, which the
    /// REFINE phase may refine with some of the charcoal - so the exact expectation is: all wood
    /// is turned into charcoal, all charcoal is used, and smelted == charcoal made minus charcoal
    /// used by iron refines. Roster, stamina and MCM values are restored afterwards.
    /// </remarks>
    public sealed class CharcoalLimitScenario : IScenario
    {
        private const int WoodCount = 4;
        private const int SmeltSharePercent = 50;

        public string Id => "smithing.charcoal-limit";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            SmithingSuiteMcmSettings settings = SmithingSuiteMcmSettings.Instance;
            ctx.Check("setup.mcm", settings != null, "SmithingSuiteMcmSettings.Instance != null", settings != null ? "ok" : "null");
            if (settings == null)
            {
                yield break;
            }

            ICraftingCampaignBehavior crafting = Campaign.Current.GetCampaignBehavior<ICraftingCampaignBehavior>();
            ctx.Check("setup.crafting", crafting != null, "ICraftingCampaignBehavior registered", crafting != null ? "ok" : "null");
            if (crafting == null)
            {
                yield break;
            }

            SmithingModel smithingModel = Campaign.Current.Models.SmithingModel;
            ctx.Check("setup.smithing-model", smithingModel != null, "Models.SmithingModel != null", smithingModel != null ? "ok" : "null");
            if (smithingModel == null)
            {
                yield break;
            }

            Hero hero = Hero.MainHero;
            List<Hero> smiths = SmeltScenarioSupport.GetSmiths();
            ctx.Check("setup.main-hero-smith", smiths.Contains(hero), "main hero is an available smith", smiths.Contains(hero) ? "ok" : "missing");
            if (!smiths.Contains(hero))
            {
                yield break;
            }

            ItemObject weapon = SmeltScenarioSupport.FindOrdinaryWeapons(smithingModel,
                (item, output) => output[SmeltScenarioSupport.WoodOrdinal] == 0).FirstOrDefault();
            ctx.Check("setup.weapon", weapon != null, "an ordinary weapon whose smelt costs 1 charcoal and yields no wood",
                weapon == null ? "none found" : weapon.StringId);
            if (weapon == null)
            {
                yield break;
            }

            // The wood -> charcoal formula is index 0 of vanilla's per-hero list; read it instead of
            // assuming its counts, so a CharcoalMaker hero (3 instead of 1) is still exact.
            List<Crafting.RefiningFormula> formulas = smithingModel.GetRefiningFormulas(hero).ToList();
            Crafting.RefiningFormula woodFormula = formulas.Count > 0 ? formulas[0] : default(Crafting.RefiningFormula);
            bool woodFormulaOk = formulas.Count > 0 && woodFormula.Input1 == CraftingMaterials.Wood
                && woodFormula.Output == CraftingMaterials.Charcoal && woodFormula.Input1Count > 0 && woodFormula.OutputCount > 0;
            ctx.Check("setup.wood-formula", woodFormulaOk, "formula [0] is Wood -> Charcoal",
                formulas.Count == 0 ? "no formulas" : woodFormula.Input1 + " " + woodFormula.Input1Count + " -> " + woodFormula.Output + " " + woodFormula.OutputCount);
            if (!woodFormulaOk)
            {
                yield break;
            }

            int woodPerRefine = woodFormula.Input1Count;
            int charcoalPerRefine = woodFormula.OutputCount;
            int charcoalCeiling = WoodCount / woodPerRefine * charcoalPerRefine;
            int weaponCount = charcoalCeiling + 2;

            int smeltCost = smithingModel.GetEnergyCostForSmelting(weapon, hero);
            int refineCost = smithingModel.GetEnergyCostForRefining(ref woodFormula, hero);
            int maxStamina = crafting.GetMaxHeroCraftingStamina(hero);
            int smeltBudget = maxStamina * SmeltSharePercent / 100;
            ctx.Log("weapon " + weapon.StringId + ", charcoal per refine " + charcoalPerRefine + " from wood " + woodPerRefine
                + ", smelt cost " + smeltCost + ", refine cost " + refineCost + ", max stamina " + maxStamina);

            // At least one charcoal refine plus one smelt must fit the first phase's share, or (b)
            // could legitimately smelt nothing.
            ctx.Check("setup.budget", smeltBudget >= refineCost + smeltCost,
                ">= refine " + refineCost + " + smelt " + smeltCost, smeltBudget.ToString());
            if (smeltBudget < refineCost + smeltCost)
            {
                yield break;
            }

            // Upper bound of what (b) can spend: every wood refine, plus one action per charcoal -
            // a smelt or an iron refine, whichever costs more. With this much stamina, charcoal is
            // the only limit, which is what (b) asserts.
            int staminaForAll = WoodCount / woodPerRefine * refineCost + charcoalCeiling * System.Math.Max(smeltCost, refineCost);
            ctx.Check("setup.stamina-for-all", maxStamina >= staminaForAll, ">= " + staminaForAll, maxStamina.ToString());
            if (maxStamina < staminaForAll)
            {
                yield break;
            }

            ItemRoster roster = MobileParty.MainParty.ItemRoster;
            ItemObject charcoal = smithingModel.GetCraftingMaterialItem(CraftingMaterials.Charcoal);
            ItemObject wood = smithingModel.GetCraftingMaterialItem(CraftingMaterials.Wood);

            int shareBefore = SmithingSuiteConfig.SmeltStaminaSharePercent;
            int maxValueBefore = settings.MaxSmeltValue;
            var refinePin = new RefinePolicyPin();
            var stamina = new SoloSmithStamina(crafting, smiths);
            var stash = new SmithingInputStash(roster, SmeltScenarioSupport.GetCraftingMaterials(smithingModel));
            try
            {
                ctx.Log("stashed " + stash.StashedCount + " smeltable weapons and crafting materials");
                ctx.Check("setup.empty", stash.CountLeft() == 0, "0 smithing inputs left", stash.CountLeft().ToString());
                if (stash.CountLeft() != 0)
                {
                    yield break;
                }

                SmithingSuiteConfig.SmeltStaminaSharePercent = SmeltSharePercent;
                settings.MaxSmeltValue = 0;
                refinePin.Pin();
                SmithingSuiteMcmSettings.Apply();

                // --- (a) no wood, no charcoal ------------------------------------------------
                roster.AddToCounts(weapon, weaponCount);
                stamina.Apply(hero);

                yield return ScenarioStep.Ticks(1);

                var connectorA = new RecordingConnector(roster, smithingModel);
                RunReport reportA = SmeltScenarioSupport.Run(connectorA, null);

                int smeltedA = SmeltScenarioSupport.SumSmelted(reportA);
                ctx.Check("a.smelted", smeltedA == 0, "0", smeltedA.ToString());
                ctx.Check("a.nothing-happened", reportA.NothingHappened, "True", reportA.NothingHappened.ToString());
                int executedA = connectorA.Actions.Count(action => action.Succeeded);
                ctx.Check("a.no-action", executedA == 0, "0 executed smelts or refines", executedA.ToString());
                int weaponsA = SmeltScenarioSupport.CountItem(roster, weapon);
                ctx.Check("a.weapons.unchanged", weaponsA == weaponCount, weaponCount.ToString(), weaponsA.ToString());
                int charcoalA = SmeltScenarioSupport.CountItem(roster, charcoal);
                ctx.Check("a.charcoal.unchanged", charcoalA == 0, "0", charcoalA.ToString());

                // --- (b) no charcoal, a little wood ------------------------------------------
                stash.Clear();
                roster.AddToCounts(weapon, weaponCount);
                roster.AddToCounts(wood, WoodCount);
                stamina.Apply(hero);

                var connectorB = new RecordingConnector(roster, smithingModel);
                RunReport reportB = SmeltScenarioSupport.Run(connectorB, null);
                foreach (ObservedAction action in connectorB.Actions)
                {
                    ctx.Log("b: " + action);
                }

                List<ObservedAction> executed = connectorB.Actions.Where(action => action.Succeeded).ToList();
                List<ObservedAction> smelts = executed.Where(action => action.IsSmelt).ToList();
                List<ObservedAction> charcoalRefines = executed.Where(action => !action.IsSmelt && action.CharcoalDelta > 0).ToList();
                List<ObservedAction> ironRefines = executed.Where(action => !action.IsSmelt && action.CharcoalDelta < 0).ToList();
                int smeltedB = SmeltScenarioSupport.SumSmelted(reportB);
                int charcoalMade = charcoalRefines.Sum(action => action.CharcoalDelta);
                int charcoalUsedByIron = -ironRefines.Sum(action => action.CharcoalDelta);

                // The plan only contains smelts the simulated charcoal can pay, so the live guard
                // in ExecuteSmelt must never have had to refuse one.
                List<ObservedAction> refusedSmelts = connectorB.Actions.Where(action => action.IsSmelt && !action.Succeeded).ToList();
                ctx.Check("b.no-refused-smelt", refusedSmelts.Count == 0, "every planned smelt succeeded",
                    refusedSmelts.Count == 0 ? "ok" : string.Join("; ", refusedSmelts.Select(action => action.ToString())));

                ctx.Check("b.smelted", smeltedB >= 1, ">= 1", smeltedB.ToString());
                ctx.Check("b.report-matches", smeltedB == smelts.Count, "report smelted == executed smelts (" + smelts.Count + ")", smeltedB.ToString());

                ObservedAction first = executed.FirstOrDefault();
                bool charcoalFirst = first != null && !first.IsSmelt && first.CharcoalDelta > 0;
                ctx.Check("b.charcoal-first", charcoalFirst, "first executed action is a wood -> charcoal refine",
                    first == null ? "nothing executed" : first.ToString());

                bool refinesExact = charcoalRefines.All(action => action.CharcoalDelta == charcoalPerRefine && action.WoodDelta == -woodPerRefine);
                ctx.Check("b.charcoal-refine.yield", charcoalRefines.Count > 0 && refinesExact,
                    "each charcoal refine: wood -" + woodPerRefine + ", charcoal +" + charcoalPerRefine,
                    string.Join("; ", charcoalRefines.Select(action => action.ToString())));

                ctx.Check("b.charcoal-made.max", charcoalMade <= charcoalCeiling,
                    "<= " + charcoalCeiling + " (" + WoodCount + " wood / " + woodPerRefine + " x " + charcoalPerRefine + ")", charcoalMade.ToString());
                ctx.Check("b.smelted.le.charcoal-made", smeltedB <= charcoalMade, "<= " + charcoalMade, smeltedB.ToString());

                // The core of the rule: a smelt with an empty stock would leave the charcoal at 0
                // (the roster cannot go below 0) instead of taking the model's one charcoal.
                List<ObservedAction> unpaid = smelts.Where(action => action.CharcoalBefore < 1 || action.CharcoalDelta != -1).ToList();
                ctx.Check("b.every-smelt-paid", unpaid.Count == 0, "every smelt: charcoal before >= 1 and change -1",
                    unpaid.Count == 0 ? "ok" : string.Join("; ", unpaid.Select(action => action.ToString())));

                int minCharcoal = executed.Count == 0 ? 0 : executed.Min(action => action.CharcoalAfter);
                ctx.Check("b.charcoal.never-negative", minCharcoal >= 0, ">= 0 after every action", minCharcoal.ToString());

                int weaponsB = SmeltScenarioSupport.CountItem(roster, weapon);
                ctx.Check("b.weapons.drop", weaponCount - weaponsB == smeltedB, "dropped by smelted (" + smeltedB + ")",
                    weaponCount + " - " + weaponsB + " = " + (weaponCount - weaponsB));

                // The weapon yields no wood, so every piece of wood that left went into charcoal.
                int woodB = SmeltScenarioSupport.CountItem(roster, wood);
                int expectedWood = WoodCount - charcoalRefines.Count * woodPerRefine;
                ctx.Check("b.wood", woodB == expectedWood, expectedWood + " (" + WoodCount + " - " + charcoalRefines.Count + " x " + woodPerRefine + ")", woodB.ToString());

                // Charcoal - not stamina (setup.stamina-for-all), not the weapon count (two spare) -
                // was the limit: no wood left for another refine, no charcoal left, and every
                // charcoal made went into a smelt or an iron refine.
                ctx.Check("b.wood.used-up", woodB < woodPerRefine, "< " + woodPerRefine + " (not enough for another refine)", woodB.ToString());
                int charcoalEndB = SmeltScenarioSupport.CountItem(roster, charcoal);
                ctx.Check("b.charcoal.used-up", charcoalEndB == 0, "0", charcoalEndB.ToString());
                ctx.Check("b.limited-by-charcoal", smeltedB == charcoalMade - charcoalUsedByIron,
                    "smelted == charcoal made " + charcoalMade + " - used by iron refines " + charcoalUsedByIron,
                    smeltedB.ToString());
            }
            finally
            {
                SmeltScenarioSupport.RestoreStep(ctx, "roster", stash.Restore);
                SmeltScenarioSupport.RestoreStep(ctx, "stamina", stamina.Restore);
                SmeltScenarioSupport.RestoreStep(ctx, "mcm", () =>
                {
                    SmithingSuiteConfig.SmeltStaminaSharePercent = shareBefore;
                    settings.MaxSmeltValue = maxValueBefore;
                    refinePin.Restore();
                    SmithingSuiteMcmSettings.Apply();
                });
            }
        }
    }
}
