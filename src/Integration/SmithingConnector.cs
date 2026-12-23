using System;
using System.Collections.Generic;
using System.Linq;
using Helpers;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.CampaignBehaviors;
using TaleWorlds.CampaignSystem.CharacterDevelopment;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.CampaignSystem.Roster;
using TaleWorlds.Core;
using TaleWorlds.Library;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// The single class touching TaleWorlds smithing APIs. Everything else in the mod (planner,
    /// behavior) only ever sees <see cref="ISmithingConnector"/> and the engine-free Logic types.
    /// </summary>
    public sealed class SmithingConnector : ISmithingConnector
    {
        // Matches MaterialStock's internal slot count (IronOre=0 .. Charcoal=8).
        private const int MaterialOrdinalCount = 9;

        // Vanilla CraftingMaterials.Charcoal - the slot GetSmeltingOutputForItem charges one
        // charcoal from per smelt (AddSmeltingReductions ends with quantities[8]--).
        private const int CharcoalOrdinal = 8;

        public IReadOnlyList<SmithSnapshot> GetSmiths()
        {
            var behavior = Campaign.Current?.GetCampaignBehavior<ICraftingCampaignBehavior>();
            if (behavior == null)
            {
                return new List<SmithSnapshot>();
            }

            // CraftingHelper.GetAvailableHeroesForCrafting() evaluates
            // PartyBase.MainParty.MemberRoster.GetTroopRoster() EAGERLY as the LINQ query
            // source (not lazily on enumeration), so a null MainParty/MemberRoster throws a
            // NullReferenceException from the call itself - before a post-call "heroes == null"
            // check could ever catch it. Check the precondition explicitly instead.
            if (PartyBase.MainParty?.MemberRoster == null)
            {
                return new List<SmithSnapshot>();
            }

            var heroes = CraftingHelper.GetAvailableHeroesForCrafting();

            // GetEnergyCostForSmelting is flat per-smith and item-independent (see
            // SmithSnapshot.SmeltEnergyCost), so any smeltable item works as the probe. If the
            // party carries none right now, the cost is unknowable - fall back to 0 rather than
            // inventing a number; SmithSnapshot.Capacity already treats a non-positive cost as
            // "this smith can't smelt", which is the correct behaviour here too.
            ItemObject representativeItem = GetFirstSmeltableItem();

            var snapshots = new List<SmithSnapshot>();
            foreach (Hero hero in heroes)
            {
                if (hero == null)
                {
                    continue;
                }

                int stamina = behavior.GetHeroCraftingStamina(hero);
                int maxStamina = behavior.GetMaxHeroCraftingStamina(hero);
                int smeltEnergyCost = representativeItem == null
                    ? 0
                    : Campaign.Current.Models.SmithingModel.GetEnergyCostForSmelting(representativeItem, hero);

                // CONTRACT: materialised ONCE here via .ToList() and never re-sorted or filtered.
                // GetRefiningFormulas is per-hero and perk-gated, so there is no stable global id
                // for a formula - the planner only ever carries a FormulaIndex (this list's
                // position), and ExecuteRefine later re-materialises the SAME hero's formula list
                // the same way to map that index back to a real RefiningFormula. If this
                // enumeration and ExecuteRefine's ever disagreed on order, the planner and
                // connector would silently execute the wrong formula.
                List<Crafting.RefiningFormula> refineFormulas =
                    Campaign.Current.Models.SmithingModel.GetRefiningFormulas(hero).ToList();
                int refineEnergyCost = GetRefineEnergyCost(refineFormulas, hero);

                snapshots.Add(new SmithSnapshot(hero.StringId, hero.Name?.ToString() ?? hero.StringId,
                    stamina, maxStamina, smeltEnergyCost, refineEnergyCost, ProjectRefineFormulas(refineFormulas),
                    hero.GetPerkValue(DefaultPerks.Crafting.CuriousSmelter),
                    hero.GetPerkValue(DefaultPerks.Crafting.PracticalSmelter),
                    hero.GetPerkValue(DefaultPerks.Crafting.PracticalRefiner)));
            }

            return snapshots;
        }

        public MaterialStock GetMaterialStock()
        {
            var stock = new MaterialStock();
            ItemRoster roster = PartyBase.MainParty?.MobileParty?.ItemRoster;
            if (roster == null)
            {
                return stock;
            }

            for (int ordinal = 0; ordinal < MaterialOrdinalCount; ordinal++)
            {
                ItemObject materialItem =
                    Campaign.Current.Models.SmithingModel.GetCraftingMaterialItem((CraftingMaterials)ordinal);
                if (materialItem == null)
                {
                    continue;
                }

                stock.Set(ordinal, CountItemInRoster(roster, materialItem));
            }

            return stock;
        }

        public IReadOnlyList<SmeltCandidate> GetSmeltCandidates()
        {
            ItemRoster roster = PartyBase.MainParty?.MobileParty?.ItemRoster;
            if (roster == null)
            {
                return new List<SmeltCandidate>();
            }

            // Optional: TemplateHasUnopenedParts just degrades to false (see HasUnopenedParts)
            // when there is no crafting behavior to ask - the roster/lock contract below must
            // not tighten just because this extra bit of info is unavailable.
            var behavior = Campaign.Current?.GetCampaignBehavior<ICraftingCampaignBehavior>();

            HashSet<string> lockedKeys = GetLockedKeys();

            // PERFORMANCE: IsOpened() walks every piece of a CraftingTemplate, and this method is
            // called once per candidate - many candidates share the same template (e.g. several
            // stacks of different swords all feeding "OneHandedSword"). Caching the per-template
            // result for the duration of this single call turns an otherwise-quadratic roster scan
            // (candidates x pieces-per-template) into one piece-walk per distinct template.
            var unopenedPartsByTemplateId = new Dictionary<string, bool>();

            // One candidate per roster STACK (item + modifier), keyed by the lock key: a plain and
            // a Fine stack of the same sword are two candidates, so the guard can block the Fine
            // one while the plain one is smelted, and ExecuteSmelt hits exactly the stack the
            // planner chose (SPEC-SLICE7 D). Protected stacks are NOT filtered here - SmeltGuard
            // decides, and the trace shows the block list.
            var candidates = new List<SmeltCandidate>();
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement element = roster[i];
                ItemObject item = element.EquipmentElement.Item;
                if (item == null || item.WeaponDesign == null)
                {
                    continue;
                }

                // Locked stacks are still reported (never silently dropped) so the planner is
                // the single place that decides what to do with the lock.
                string stackKey = BuildLockKey(element.EquipmentElement);
                bool isLocked = lockedKeys.Contains(stackKey);

                // Guard: WeaponDesign.Template can itself be null for a malformed/edge-case
                // design - fall back to "no template info" rather than throwing or skipping the
                // item, matching the empty-TemplateId contract on SmeltCandidate.
                CraftingTemplate template = item.WeaponDesign.Template;
                string templateId = template?.StringId ?? "";
                bool templateHasUnopenedParts = template != null && behavior != null
                    && HasUnopenedParts(behavior, template, unopenedPartsByTemplateId);

                candidates.Add(CreateCandidate(element, stackKey, isLocked, templateId, templateHasUnopenedParts));
            }

            return candidates;
        }

        // Shared by GetSmeltCandidates, ExecuteSmelt's guard re-check and the bulk / hold Enter steps, so every
        // place that asks SmeltGuard describes a stack by the same mapping.
        internal static SmeltCandidate CreateCandidate(ItemRosterElement element, string stackKey, bool isLocked,
            string templateId, bool templateHasUnopenedParts)
        {
            ItemObject item = element.EquipmentElement.Item;
            ItemModifier modifier = element.EquipmentElement.ItemModifier;

            // ItemQualityLevel mirrors vanilla ItemQuality member for member (see its doc), so the
            // ordinal cast is exact. No modifier means vanilla's own default quality, Common.
            var quality = (ItemQualityLevel)(int)(modifier?.ItemQuality ?? ItemQuality.Common);

            return new SmeltCandidate(item.StringId, item.Name?.ToString() ?? item.StringId,
                element.Amount, isLocked, item.Value, templateId, templateHasUnopenedParts,
                stackKey, GetSmeltingDeltas(item), item.IsCraftedByPlayer, quality, item.NotMerchandise);
        }

        // The full smelt output is read from the game per item (D2), never assumed, so a modded
        // piece whose smelt yields charcoal or wood stays correct and the simulated run (RunState)
        // moves the same materials as the game.
        // The model's smelt output per material slot (negative = consumed), always
        // MaterialOrdinalCount long. Falls back to the vanilla -1 charcoal if the model returns a
        // short array - assuming "free" would silently reopen the charcoal bug.
        private static int[] GetSmeltingDeltas(ItemObject item)
        {
            var deltas = new int[MaterialOrdinalCount];
            int[] output = Campaign.Current.Models.SmithingModel.GetSmeltingOutputForItem(item);
            if (output != null)
            {
                Array.Copy(output, deltas, Math.Min(output.Length, MaterialOrdinalCount));
            }

            if (output == null || output.Length <= CharcoalOrdinal)
            {
                deltas[CharcoalOrdinal] = SmeltCandidate.VanillaCharcoalDelta;
            }

            return deltas;
        }

        // True when at least one piece of the template is not yet unlocked - i.e. smelting an
        // item that feeds this template can still make research progress. Cache is keyed by
        // template StringId and lives only for the caller's single GetSmeltCandidates() call -
        // see the PERFORMANCE note at the call site for why caching matters here.
        private static bool HasUnopenedParts(ICraftingCampaignBehavior behavior, CraftingTemplate template,
            Dictionary<string, bool> unopenedPartsByTemplateId)
        {
            bool cached;
            if (unopenedPartsByTemplateId.TryGetValue(template.StringId, out cached))
            {
                return cached;
            }

            // Defensive, matching the rest of this file (code review Slice 6 finding E.1):
            // template.Pieces has no documented non-null guarantee, so a malformed/edge-case
            // template degrades to "no unopened parts" rather than throwing out of GetSmeltCandidates.
            bool hasUnopenedParts = false;
            if (template.Pieces != null)
            {
                foreach (CraftingPiece piece in template.Pieces)
                {
                    if (!behavior.IsOpened(piece, template))
                    {
                        hasUnopenedParts = true;
                        break;
                    }
                }
            }

            unopenedPartsByTemplateId[template.StringId] = hasUnopenedParts;
            return hasUnopenedParts;
        }

        public bool ExecuteSmelt(string heroId, string stackKey)
        {
            var behavior = Campaign.Current?.GetCampaignBehavior<ICraftingCampaignBehavior>();
            ItemRoster roster = PartyBase.MainParty?.MobileParty?.ItemRoster;
            if (behavior == null || roster == null)
            {
                LogSmeltAttempt(heroId, stackKey, false, "no crafting behavior or item roster");
                return false;
            }

            Hero hero = FindSmith(heroId);
            if (hero == null)
            {
                LogSmeltAttempt(heroId, stackKey, false, "hero not found among available smiths");
                return false;
            }

            ItemRosterElement matchedElement;
            if (!TryFindStack(roster, stackKey, out matchedElement))
            {
                LogSmeltAttempt(heroId, stackKey, false, "stack not found in roster");
                return false;
            }

            // From here on the stack is known, so log it readably (name and modifier apart)
            // instead of by the glued lock key.
            string stackDescription = DescribeStack(matchedElement.EquipmentElement);

            // Defense in depth (SPEC-SLICE7 D): the planner already filters with SmeltGuard, but
            // DoSmelting itself protects nothing, so the boundary re-checks the FIXED rules
            // (locked, player-crafted, not merchandise, Fine+) against the live stack - no caller can smelt those,
            // even one that bypasses the planner. The configurable value limit is deliberately
            // not re-checked here: it is a run option (SmithingRunOptions.GuardRules), and reading
            // it again from global config would make a second source of truth that could disagree
            // with the rules the caller planned with.
            bool isLocked = GetLockedKeys().Contains(stackKey);
            SmeltBlockReason blockReason = SmeltGuard.Evaluate(
                CreateCandidate(matchedElement, stackKey, isLocked, "", false), SmeltGuardRules.Default);
            if (blockReason != SmeltBlockReason.None)
            {
                LogSmeltAttempt(heroId, stackDescription, false, "protected stack: " + blockReason);
                return false;
            }

            ItemObject item = matchedElement.EquipmentElement.Item;

            // The plan was computed against a snapshot; the world may have moved since (another
            // action already spent this hero's stamina), so re-check against live state rather
            // than trusting the plan blindly.
            int smeltEnergyCost = Campaign.Current.Models.SmithingModel.GetEnergyCostForSmelting(item, hero);
            int stamina = behavior.GetHeroCraftingStamina(hero);
            if (stamina <= SmithSnapshot.VanillaStaminaFloor || stamina < smeltEnergyCost)
            {
                LogSmeltAttempt(heroId, stackDescription, false,
                    "stamina " + stamina + " too low for cost " + smeltEnergyCost + " (floor " + SmithSnapshot.VanillaStaminaFloor + ")");
                return false;
            }

            // Same pattern for materials, and the hard guard behind the planner's charcoal
            // simulation: vanilla's DoSmelting just calls AddToCounts for every output slot without
            // checking (the smithy UI greys the button out instead), so without this a stale plan
            // could drive the stock below 0 - the "smelting is free of charcoal" bug (SPEC-SLICE7 A).
            // All slots, not just charcoal, matching vanilla CraftingVM.HaveMaterialsNeeded: a
            // modded smelt output may consume another material too.
            int[] deltas = GetSmeltingDeltas(item);
            for (int ordinal = 0; ordinal < MaterialOrdinalCount; ordinal++)
            {
                if (deltas[ordinal] >= 0)
                {
                    continue;
                }

                var material = (CraftingMaterials)ordinal;
                int inStock = CountMaterialInRoster(roster, material);
                if (inStock + deltas[ordinal] < 0)
                {
                    LogSmeltAttempt(heroId, stackDescription, false,
                        "not enough " + material + " (" + inStock + " in stock, smelt needs " + (-deltas[ordinal]) + ")");
                    return false;
                }
            }

            behavior.DoSmelting(hero, matchedElement.EquipmentElement);
            LogSmeltAttempt(heroId, stackDescription, true, null);
            return true;
        }

        public bool ExecuteRefine(string heroId, int formulaIndex)
        {
            var behavior = Campaign.Current?.GetCampaignBehavior<ICraftingCampaignBehavior>();
            if (behavior == null)
            {
                LogRefineAttempt(heroId, formulaIndex, "?", false, "no crafting behavior");
                return false;
            }

            Hero hero = FindSmith(heroId);
            if (hero == null)
            {
                LogRefineAttempt(heroId, formulaIndex, "?", false, "hero not found among available smiths");
                return false;
            }

            // Re-resolve the formula fresh rather than trusting the planner's snapshot: perks or
            // game state may have moved since planning, and formulaIndex is only meaningful
            // against a re-materialisation of THIS hero's own GetRefiningFormulas list (see the
            // stability contract documented in GetSmiths()).
            List<Crafting.RefiningFormula> formulas =
                Campaign.Current.Models.SmithingModel.GetRefiningFormulas(hero).ToList();
            if (formulaIndex < 0 || formulaIndex >= formulas.Count)
            {
                LogRefineAttempt(heroId, formulaIndex, "?", false,
                    "formula index out of range (hero currently has " + formulas.Count + ")");
                return false;
            }

            Crafting.RefiningFormula formula = formulas[formulaIndex];
            // Built only when it will actually be read: LogRefineAttempt is a no-op when
            // verbose logging is off, so building this description eagerly on every refine
            // execution would be wasted work in the common (non-verbose) case.
            string description = SmithingLog.IsVerbose ? DescribeFormula(formulaIndex, formula) : null;

            // The plan was computed against a snapshot; the world may have moved since (another
            // action already spent this hero's stamina or consumed materials another action
            // just produced), so re-check stamina AND materials against live state rather than
            // trusting the plan blindly - same defensive pattern as ExecuteSmelt, which
            // re-resolves its item against the live roster instead of trusting the plan.
            int refineEnergyCost = Campaign.Current.Models.SmithingModel.GetEnergyCostForRefining(ref formula, hero);
            int stamina = behavior.GetHeroCraftingStamina(hero);
            if (stamina <= SmithSnapshot.VanillaStaminaFloor || stamina < refineEnergyCost)
            {
                LogRefineAttempt(heroId, formulaIndex, description, false,
                    "stamina " + stamina + " too low for cost " + refineEnergyCost + " (floor " + SmithSnapshot.VanillaStaminaFloor + ")");
                return false;
            }

            ItemRoster materialRoster = PartyBase.MainParty?.MobileParty?.ItemRoster;
            if (materialRoster == null || !HasEnoughMaterials(formula, materialRoster))
            {
                LogRefineAttempt(heroId, formulaIndex, description, false, "insufficient materials in roster");
                return false;
            }

            behavior.DoRefinement(hero, formula);
            LogRefineAttempt(heroId, formulaIndex, description, true, null);
            return true;
        }

        // Positive uses vanilla's positive status green (#61BF55FF, the same as the overview's materials table);
        // Neutral leaves InformationMessage's own default (Color.White), matching how vanilla reports
        // the overwhelming majority of its messages.
        private static readonly Color PositiveColor = Color.ConvertStringToColor("#61BF55FF");

        public void Report(string message, ReportTone tone = ReportTone.Neutral)
        {
            InformationManager.DisplayMessage(tone == ReportTone.Positive
                ? new InformationMessage(message, PositiveColor)
                : new InformationMessage(message));
        }

        private static Hero FindSmith(string heroId)
        {
            // See GetSmiths() for why this precondition check is required:
            // CraftingHelper.GetAvailableHeroesForCrafting() evaluates
            // PartyBase.MainParty.MemberRoster.GetTroopRoster() EAGERLY as the LINQ query
            // source (not lazily on enumeration), so a null MainParty/MemberRoster throws a
            // NullReferenceException from the call itself - before a post-call "heroes == null"
            // check could ever catch it. Check the precondition explicitly instead.
            if (PartyBase.MainParty?.MemberRoster == null)
            {
                return null;
            }

            var heroes = CraftingHelper.GetAvailableHeroesForCrafting();

            foreach (Hero hero in heroes)
            {
                if (hero != null && hero.StringId == heroId)
                {
                    return hero;
                }
            }

            return null;
        }

        // Resolves the exact stack by its lock key (item id + modifier id). The roster merges equal
        // EquipmentElements into one stack, so the key names at most one element. Lock and guard
        // state are judged by the caller, not skipped here, so a refusal can say WHY.
        private static bool TryFindStack(ItemRoster roster, string stackKey, out ItemRosterElement matchedElement)
        {
            for (int i = 0; i < roster.Count; i++)
            {
                ItemRosterElement element = roster[i];
                if (element.EquipmentElement.Item == null || element.Amount <= 0)
                {
                    continue;
                }

                if (BuildLockKey(element.EquipmentElement) == stackKey)
                {
                    matchedElement = element;
                    return true;
                }
            }

            matchedElement = default(ItemRosterElement);
            return false;
        }

        // GetEnergyCostForRefining is flat per-smith and formula-independent (see
        // SmithSnapshot.RefineEnergyCost), so any one of the hero's own formulas works as the
        // probe - the ref parameter forces a local variable, it cannot be passed a property or
        // loop variable directly. Falls back to 0 (== "can't refine", per RefineCapacity) when
        // the hero currently has no unlocked formula to probe with.
        private static int GetRefineEnergyCost(List<Crafting.RefiningFormula> formulas, Hero hero)
        {
            if (formulas.Count == 0)
            {
                return 0;
            }

            Crafting.RefiningFormula representative = formulas[0];
            return Campaign.Current.Models.SmithingModel.GetEnergyCostForRefining(ref representative, hero);
        }

        // Per-action execution detail is logged HERE (not in SmithingBehavior) because this is
        // the only layer that knows WHY an attempt failed (hero gone, item locked, stamina too
        // low) - the behavior only ever sees the bool return value.
        // stack: DescribeStack's text once the stack is found, else the raw stack key.
        private static void LogSmeltAttempt(string heroId, string stack, bool success, string failReason)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            string status = success ? "OK  " : "FAIL";
            string line = "  " + status + " " + heroId + " -> " + stack;
            if (!success && failReason != null)
            {
                line += " (" + failReason + ")";
            }

            SmithingLog.Line(line);
        }

        private static void LogRefineAttempt(string heroId, int formulaIndex, string description, bool success, string failReason)
        {
            if (!SmithingLog.IsVerbose)
            {
                return;
            }

            string status = success ? "OK  " : "FAIL";
            string line = "  " + status + " " + heroId + " -> [" + formulaIndex + "] " + description;
            if (!success && failReason != null)
            {
                line += " (" + failReason + ")";
            }

            SmithingLog.Line(line);
        }

        // Same field mapping as ProjectRefineFormulas, applied to a single formula - reused here
        // purely to get a readable "Wood 2 -> Charcoal 3" style description for the execution log.
        private static string DescribeFormula(int formulaIndex, Crafting.RefiningFormula formula)
        {
            return SmithingLog.Describe(new RefineFormulaSnapshot(
                formulaIndex,
                (int)formula.Input1, formula.Input1Count,
                (int)formula.Input2, formula.Input2Count,
                (int)formula.Output, formula.OutputCount,
                (int)formula.Output2, formula.Output2Count));
        }

        private static IReadOnlyList<RefineFormulaSnapshot> ProjectRefineFormulas(List<Crafting.RefiningFormula> formulas)
        {
            var snapshots = new List<RefineFormulaSnapshot>(formulas.Count);
            for (int i = 0; i < formulas.Count; i++)
            {
                Crafting.RefiningFormula formula = formulas[i];
                snapshots.Add(new RefineFormulaSnapshot(
                    i,
                    (int)formula.Input1, formula.Input1Count,
                    (int)formula.Input2, formula.Input2Count,
                    (int)formula.Output, formula.OutputCount,
                    (int)formula.Output2, formula.Output2Count));
            }

            return snapshots;
        }

        // Honours vanilla's "Input2Count == 0 means no second input" convention (see
        // RefineFormulaSnapshot.HasSecondInput) rather than requiring a phantom zero count.
        private static bool HasEnoughMaterials(Crafting.RefiningFormula formula, ItemRoster roster)
        {
            if (!HasEnoughMaterial(roster, formula.Input1, formula.Input1Count))
            {
                return false;
            }

            if (formula.Input2Count > 0 && !HasEnoughMaterial(roster, formula.Input2, formula.Input2Count))
            {
                return false;
            }

            return true;
        }

        private static bool HasEnoughMaterial(ItemRoster roster, CraftingMaterials material, int requiredCount)
        {
            ItemObject materialItem = Campaign.Current.Models.SmithingModel.GetCraftingMaterialItem(material);
            if (materialItem == null)
            {
                return false;
            }

            return CountItemInRoster(roster, materialItem) >= requiredCount;
        }

        // Missing material item (should not happen in vanilla) counts as 0 - the conservative
        // answer for a stock check that guards against going below 0.
        private static int CountMaterialInRoster(ItemRoster roster, CraftingMaterials material)
        {
            ItemObject materialItem = Campaign.Current.Models.SmithingModel.GetCraftingMaterialItem(material);
            return materialItem == null ? 0 : CountItemInRoster(roster, materialItem);
        }

        private static int CountItemInRoster(ItemRoster roster, ItemObject item)
        {
            int count = 0;
            for (int i = 0; i < roster.Count; i++)
            {
                if (roster[i].EquipmentElement.Item == item)
                {
                    count += roster[i].Amount;
                }
            }

            return count;
        }

        private static ItemObject GetFirstSmeltableItem()
        {
            ItemRoster roster = PartyBase.MainParty?.MobileParty?.ItemRoster;
            if (roster == null)
            {
                return null;
            }

            for (int i = 0; i < roster.Count; i++)
            {
                ItemObject item = roster[i].EquipmentElement.Item;
                if (item != null && item.WeaponDesign != null)
                {
                    return item;
                }
            }

            return null;
        }

        // Lock key convention proven by the shipping AutoTrader: item StringId, with
        // ItemModifier.StringId appended when the element carries a modifier.
        private static string BuildLockKey(EquipmentElement equipmentElement)
        {
            string key = equipmentElement.Item.StringId;
            if (equipmentElement.ItemModifier != null)
            {
                key += equipmentElement.ItemModifier.StringId;
            }

            return key;
        }

        // e.g. "Long Sword / Fine (sword_long / fine)" - name and modifier kept apart, unlike the
        // lock key, which glues the two ids together.
        private static string DescribeStack(EquipmentElement equipmentElement)
        {
            ItemObject item = equipmentElement.Item;
            ItemModifier modifier = equipmentElement.ItemModifier;
            string name = item.Name?.ToString() ?? item.StringId;
            if (modifier == null)
            {
                return name + " (" + item.StringId + ")";
            }

            string modifierName = modifier.Name?.ToString() ?? modifier.StringId;
            return name + " / " + modifierName + " (" + item.StringId + " / " + modifier.StringId + ")";
        }

        private static HashSet<string> GetLockedKeys()
        {
            var locks = Campaign.Current?.GetCampaignBehavior<IViewDataTracker>()?.GetInventoryLocks();
            return locks == null ? new HashSet<string>() : new HashSet<string>(locks);
        }
    }
}
