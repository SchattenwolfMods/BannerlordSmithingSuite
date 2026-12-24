using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-1: with surplus crafted weapons and wood/ore in the party inventory, one smithing run
    /// smelts and refines, removes exactly the smelted weapons and keeps smelting inside the
    /// configured stamina share.
    /// </summary>
    /// <remarks>
    /// Since Slice 7 every smelt costs one charcoal and the run makes it from wood first. The setup
    /// puts no charcoal in on purpose: the wood is what pays for the smelts, so the scenario keeps
    /// passing for the reason it should. Deterministic setup: every smeltable weapon and crafting
    /// material already in the roster is stashed (so no stray charcoal pays for anything), the value
    /// limit is pinned to 0, and the weapon's stack must not be locked in the save. There is wood
    /// for every weapon's charcoal plus the ore's, so the REFINE phase still has charcoal to make
    /// after the SMELT phase; its refines are counted on their own, since the charcoal refines of
    /// the smelt phases count as refines in the report too. Since Slice 8 the run plans every phase
    /// first (<see cref="SmithingRun.Preview"/>) and then replays the plan in phase order, so the
    /// phases are told apart by their position in the replay: the first SMELT phase's charcoal
    /// refines and smelts, then the REFINE phase's refines, then the REST SMELT phase. The share
    /// check reads the main hero's live stamina right before the first action after the SMELT
    /// phase: that phase, its charcoal refines included, must stay within the share; the later REST
    /// SMELT phase may legitimately smelt with what refining leaves. Roster and MCM values are
    /// restored afterwards.
    /// </remarks>
    public sealed class SmeltThenRefineScenario : IScenario
    {
        private const string WeaponItemId = "peasant_maul_t1_2";
        // Enough that smelting all of them costs more than the smelt share (checked in setup), so
        // the smelt.stamina check below actually constrains the planner instead of passing vacuously.
        private const int WeaponCount = 12;
        private const int IronOreCount = 2;

        // Two wood per charcoal without CharcoalMaker: enough for every weapon and every ore, so the
        // SMELT phase cannot use up the wood the REFINE phase needs.
        private const int HardWoodCount = 2 * (WeaponCount + IronOreCount);
        private const int SmeltSharePercent = 50;

        public string Id => "smithing.smelt-then-refine";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            Hero hero = Hero.MainHero;
            ItemObject item = MBObjectManager.Instance.GetObject<ItemObject>(WeaponItemId);
            bool hasDesign = item != null && item.WeaponDesign != null;
            ctx.Check("setup.weapon", hasDesign, WeaponItemId + " exists with a WeaponDesign",
                item == null ? "item not found" : (hasDesign ? "ok" : "no WeaponDesign"));
            if (!hasDesign)
            {
                yield break;
            }

            bool weaponLocked = SmeltScenarioSupport.GetLockedKeys().Contains(SmeltScenarioSupport.LockKey(item, null));
            ctx.Check("setup.weapon.unlocked", !weaponLocked, WeaponItemId + " is not locked in the save", weaponLocked ? "locked" : "ok");
            if (weaponLocked)
            {
                yield break;
            }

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

            ItemRoster roster = MobileParty.MainParty.ItemRoster;
            int shareBefore = SmithingSuiteConfig.SmeltStaminaSharePercent;
            int maxValueBefore = settings.MaxSmeltValue;
            var refinePin = new RefinePolicyPin();
            var stash = new SmithingInputStash(roster, SmeltScenarioSupport.GetCraftingMaterials(smithingModel));
            try
            {
                // Other smeltables in the roster would make the before/after counts depend on the
                // planner's choice between them, and stray charcoal would pay for smelts the wood
                // should pay for - so start from an empty slate.
                ctx.Log("stashed " + stash.StashedCount + " smeltable weapons and crafting materials");
                ctx.Check("setup.empty", stash.CountLeft() == 0, "0 smithing inputs left", stash.CountLeft().ToString());
                if (stash.CountLeft() != 0)
                {
                    yield break;
                }

                roster.AddToCounts(item, WeaponCount);
                roster.AddToCounts(DefaultItems.HardWood, HardWoodCount);
                roster.AddToCounts(DefaultItems.IronOre, IronOreCount);

                crafting.SetHeroCraftingStamina(hero, crafting.GetMaxHeroCraftingStamina(hero));
                int startStamina = crafting.GetHeroCraftingStamina(hero);

                SmithingSuiteConfig.SmeltStaminaSharePercent = SmeltSharePercent;
                settings.MaxSmeltValue = 0;
                refinePin.Pin();
                SmithingSuiteMcmSettings.Apply();

                int smeltablesBefore = SmeltScenarioSupport.CountSmeltables(roster);

                int budget = startStamina * SmeltSharePercent / 100;
                int smeltAllCost = WeaponCount * smithingModel.GetEnergyCostForSmelting(item, hero);
                ctx.Check("setup.share-binding", smeltAllCost > budget,
                    "smelting all " + WeaponCount + " weapons costs more than the smelt share " + budget,
                    smeltAllCost.ToString());

                yield return ScenarioStep.Ticks(1);

                var connector = new RecordingConnector(roster, smithingModel);
                connector.StaminaProbe = () => crafting.GetHeroCraftingStamina(hero);

                // The one-click path is Preview + Execute(preview) (+ one retry after refusals); run
                // the two steps here so the plan's phase sizes are known. The refused check below
                // makes sure the retry would not have changed anything.
                RunPreview preview;
                RunOutcome outcome;
                SmithingLog.BeginRun("TestRig");
                try
                {
                    var trace = new SmithingLogTrace();
                    preview = SmithingRun.Preview(connector, SmithingBehavior.CreateRunOptions(), trace);
                    outcome = SmithingRun.Execute(connector, preview, trace);
                }
                finally
                {
                    SmithingLog.EndRun();
                }

                ctx.Check("execute.current", !outcome.IsStale, "plan executed (not stale)", outcome.IsStale ? "stale" : "ok");
                if (outcome.IsStale)
                {
                    yield break;
                }

                ctx.Check("execute.none-refused", outcome.Refused == 0, "0 refused of " + outcome.Planned + " planned",
                    outcome.Refused.ToString());
                RunReport report = outcome.Report;

                int smelted = 0;
                int refined = 0;
                foreach (RunReportEntry entry in report.Entries)
                {
                    smelted += entry.Smelted;
                    refined += entry.Refined;
                    ctx.Log(entry.HeroName + ": smelted " + entry.Smelted + ", refined " + entry.Refined
                        + ", stamina spent " + entry.StaminaSpent);
                }

                foreach (ObservedAction action in connector.Actions)
                {
                    ctx.Log(action.ToString());
                }

                ctx.Check("smelted", smelted > 0, "> 0", smelted.ToString());

                // Only what the REFINE phase itself executed - the report's refined count also
                // holds the smelt phases' charcoal refines and would pass without any real refining.
                // The replay runs the SMELT phase's actions first, then the REFINE phase's; with
                // nothing refused (checked above) the REFINE phase is exactly this slice.
                int smeltPhaseActions = preview.Smelt.CharcoalActions.Count + preview.Smelt.Actions.Count;
                int refinePhasePlanned = preview.Refine.Actions.Count;
                int refinePhaseRefines = connector.Actions.Skip(smeltPhaseActions).Take(refinePhasePlanned)
                    .Count(action => !action.IsSmelt && action.Succeeded);
                ctx.Check("refine-phase.refined", refinePhasePlanned > 0 && refinePhaseRefines == refinePhasePlanned,
                    "> 0 refines planned for the REFINE phase, all executed",
                    refinePhaseRefines + " of " + refinePhasePlanned + " (report total refined " + refined + ")");

                int smeltablesAfter = SmeltScenarioSupport.CountSmeltables(roster);
                ctx.Check("weapons.drop", smeltablesBefore - smeltablesAfter == smelted,
                    "before - after == smelted (" + smelted + ")",
                    smeltablesBefore + " - " + smeltablesAfter + " = " + (smeltablesBefore - smeltablesAfter));

                // Same integer budget as SmithSnapshot.ForSmeltShare.
                int allowed = startStamina * SmeltSharePercent / 100;
                // Live stamina right before the first action after the SMELT phase; if nothing
                // follows it, the stamina now is what the SMELT phase left.
                int? atRefineStart = connector.Actions.Count > smeltPhaseActions
                    ? connector.Actions[smeltPhaseActions].ProbedStaminaBefore
                    : crafting.GetHeroCraftingStamina(hero);
                int? smeltPhaseSpent = startStamina - atRefineStart;
                ctx.Check("smelt.stamina", smeltPhaseSpent > 0 && smeltPhaseSpent <= allowed,
                    "SMELT phase spent > 0 and <= " + allowed + " (" + SmeltSharePercent + "% of " + startStamina + ")",
                    smeltPhaseSpent.HasValue ? smeltPhaseSpent.Value.ToString() : "no stamina probe");
            }
            finally
            {
                SmeltScenarioSupport.RestoreStep(ctx, "roster", stash.Restore);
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
