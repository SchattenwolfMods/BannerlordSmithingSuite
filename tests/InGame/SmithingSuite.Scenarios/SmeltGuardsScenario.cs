using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SmithingSuite.Integration;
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
    /// SM-5: the smelt rule in game. A player-made weapon, a <c>Fine</c> stack and an ordinary stack at or below the MCM
    /// value limit are all smelted by one run; a locked stack and a weapon above the limit survive it. Also checks, before
    /// the run, that the connector reports each stack with the expected <see cref="SmeltBlockReason"/> and that
    /// <see cref="SmithingConnector.ExecuteSmelt"/> itself refuses the locked stack and the one above the limit (defense
    /// in depth).
    /// </summary>
    /// <remarks>
    /// Setup: every smeltable weapon and crafting material is stashed, only the main hero has
    /// stamina (max), the smelt share is 100 %, charcoal equals the number of pieces to be smelted, no wood. Four distinct
    /// ordinary weapons (one charcoal per smelt, read from the vanilla model) are picked: the cheapest is the ordinary
    /// stack, the most valuable stays above the limit (its own value minus 1, set on the MCM instance and bridged with
    /// Apply), two cheaper ones than that get the lock and the player-made flag.
    /// <list type="bullet">
    /// <item><b>Fine:</b> the SAME item as the ordinary stack with a vanilla <c>Fine</c>
    /// ItemModifier, added before the plain stack. Its base value is that of the ordinary item.</item>
    /// <item><b>Locked:</b> its lock key is added to the vanilla inventory lock list
    /// (IViewDataTracker.SetInventoryLocks), exactly what the inventory lock button stores.</item>
    /// <item><b>Player-made:</b> vanilla sets <c>ItemObject.IsCraftedByPlayer</c> only inside the
    /// smithy (CraftingCampaignBehavior.CreateCraftedWeaponInternal needs an active CraftingState and
    /// registers a new object for good). Least invasive: the public vanilla
    /// <c>ItemObject.InitAsPlayerCraftedItem</c> sets the flag on an existing registered item, and the
    /// scenario resets it through the property's private setter in <c>finally</c>. Flag on and off
    /// happen in the same tick with no yield in between, so no other game code runs while the
    /// item reads as player-made, and nothing is saved.</item>
    /// </list>
    /// Roster, locks, stamina, the flag and the MCM values are restored afterwards.
    /// </remarks>
    public sealed class SmeltGuardsScenario : IScenario
    {
        private const int OrdinaryCount = 3;
        private const int SmeltSharePercent = 100;
        // The ordinary stack, the Fine piece and the player-made piece.
        private const int ToSmeltCount = OrdinaryCount + 2;

        public string Id => "smithing.smelt-guards";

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

            IViewDataTracker viewData = Campaign.Current.GetCampaignBehavior<IViewDataTracker>();
            ctx.Check("setup.view-data", viewData != null, "IViewDataTracker registered", viewData != null ? "ok" : "null");
            if (viewData == null)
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

            ItemModifier fine = SmeltScenarioSupport.FindFineModifier();
            ctx.Check("setup.fine-modifier", fine != null, "a vanilla ItemModifier with quality Fine", fine == null ? "none" : fine.StringId);
            if (fine == null)
            {
                yield break;
            }

            PropertyInfo craftedFlag = typeof(ItemObject).GetProperty("IsCraftedByPlayer", BindingFlags.Instance | BindingFlags.Public);
            MethodInfo craftedFlagSetter = craftedFlag?.GetSetMethod(true);
            ctx.Check("setup.crafted-flag", craftedFlagSetter != null, "ItemObject.IsCraftedByPlayer has a setter", craftedFlagSetter != null ? "ok" : "missing");
            if (craftedFlagSetter == null)
            {
                yield break;
            }

            // FindOrdinaryWeapons skips items whose plain key is locked in the save; the Fine key of
            // the same item is a separate lock key, and a pre-existing lock on it would make the
            // Fine stack report Locked instead of None - so skip those too.
            HashSet<string> savedLocks = SmeltScenarioSupport.GetLockedKeys();
            List<ItemObject> weapons = SmeltScenarioSupport.FindOrdinaryWeapons(smithingModel,
                    (item, output) => !savedLocks.Contains(SmeltScenarioSupport.LockKey(item, fine)))
                .OrderBy(item => item.Value)
                .ToList();
            ItemObject ordinary = weapons.FirstOrDefault();
            ItemObject valuable = weapons.LastOrDefault();
            List<ItemObject> middle = weapons.Skip(1).Where(item => valuable != null && item != valuable && item.Value < valuable.Value).ToList();
            bool picked = ordinary != null && valuable != null && ordinary.Value < valuable.Value && valuable.Value > 1 && middle.Count >= 2;
            ctx.Check("setup.weapons", picked, "4 distinct ordinary weapons, three cheaper than the most valuable",
                weapons.Count + " candidates" + (picked ? ", values " + ordinary.Value + " < " + valuable.Value : ""));
            if (!picked)
            {
                yield break;
            }

            ItemObject lockedItem = middle[0];
            ItemObject crafted = middle[1];
            ctx.Log("ordinary " + ordinary.StringId + " (value " + ordinary.Value + "), fine " + ordinary.StringId + "+" + fine.StringId
                + ", locked " + lockedItem.StringId + ", player-made " + crafted.StringId
                + ", above the value limit " + valuable.StringId + " (value " + valuable.Value + ")");

            ItemRoster roster = MobileParty.MainParty.ItemRoster;
            ItemObject charcoal = smithingModel.GetCraftingMaterialItem(CraftingMaterials.Charcoal);
            string lockedKey = SmeltScenarioSupport.LockKey(lockedItem, null);
            string fineKey = SmeltScenarioSupport.LockKey(ordinary, fine);
            string craftedKey = SmeltScenarioSupport.LockKey(crafted, null);
            string valuableKey = SmeltScenarioSupport.LockKey(valuable, null);
            string ordinaryKey = SmeltScenarioSupport.LockKey(ordinary, null);

            int shareBefore = SmithingSuiteConfig.SmeltStaminaSharePercent;
            int maxValueBefore = settings.MaxSmeltValue;
            var refinePin = new RefinePolicyPin();
            List<string> locksBefore = viewData.GetInventoryLocks()?.ToList() ?? new List<string>();
            bool craftedFlagSet = false;
            var stamina = new SoloSmithStamina(crafting, smiths);
            var stash = new SmithingInputStash(roster, SmeltScenarioSupport.GetCraftingMaterials(smithingModel));
            bool verboseBefore = SmithingSuiteConfig.VerboseLogging;
            try
            {
                ctx.Log("stashed " + stash.StashedCount + " smeltable weapons and crafting materials");
                ctx.Check("setup.empty", stash.CountLeft() == 0, "0 smithing inputs left", stash.CountLeft().ToString());
                if (stash.CountLeft() != 0)
                {
                    yield break;
                }

                // Fine first, so it is the first stack of the ordinary item in the roster.
                roster.AddToCounts(new EquipmentElement(ordinary, fine), 1);
                roster.AddToCounts(ordinary, OrdinaryCount);
                roster.AddToCounts(lockedItem, 1);
                roster.AddToCounts(crafted, 1);
                roster.AddToCounts(valuable, 1);
                roster.AddToCounts(charcoal, ToSmeltCount);

                viewData.SetInventoryLocks(locksBefore.Concat(new[] { lockedKey }).ToList());

                SmithingSuiteConfig.SmeltStaminaSharePercent = SmeltSharePercent;
                int limit = valuable.Value - 1;
                settings.MaxSmeltValue = limit;
                refinePin.Pin();
                SmithingSuiteMcmSettings.Apply();

                stamina.Apply(hero);

                yield return ScenarioStep.Ticks(1);

                // From here to the reset in finally: no yield, see the remarks.
                ItemObject.InitAsPlayerCraftedItem(ref crafted);
                craftedFlagSet = true;

                // --- the connector reports each stack with the expected guard reason -----------
                SmeltGuardRules rules = SmithingBehavior.CreateRunOptions().GuardRules;
                ctx.Check("setup.value-limit", rules.MaxSmeltValue == limit, limit.ToString(), rules.MaxSmeltValue.ToString());
                IReadOnlyList<SmeltCandidate> candidates = new SmithingConnector().GetSmeltCandidates();
                CheckReason(ctx, candidates, rules, ordinaryKey, SmeltBlockReason.None);
                CheckReason(ctx, candidates, rules, fineKey, SmeltBlockReason.None);
                CheckReason(ctx, candidates, rules, lockedKey, SmeltBlockReason.Locked);
                CheckReason(ctx, candidates, rules, craftedKey, SmeltBlockReason.None);
                CheckReason(ctx, candidates, rules, valuableKey, SmeltBlockReason.AboveValueLimit);

                // --- defense in depth: the engine boundary applies the rule itself -------------
                // Stamina is full and charcoal is in stock, so a refusal here can only be the guard.
                SmithingLog.BeginRun("TestRig");
                try
                {
                    var direct = new SmithingConnector();
                    foreach (string key in new[] { lockedKey, valuableKey })
                    {
                        bool refused = !direct.ExecuteSmelt(hero.StringId, key);
                        ctx.Check("boundary.refuses." + key, refused, "ExecuteSmelt returns false", (!refused).ToString());
                    }
                }
                finally
                {
                    SmithingLog.EndRun();
                }

                int weaponsBefore = SmeltScenarioSupport.CountSmeltables(roster);
                ctx.Check("boundary.nothing-smelted", weaponsBefore == OrdinaryCount + 4, (OrdinaryCount + 4).ToString(), weaponsBefore.ToString());

                // --- the run ---------------------------------------------------------------
                // Verbose, so the mod's own log names every candidate with the reason that keeps it.
                SmithingSuiteConfig.VerboseLogging = true;
                ModLogTail logTail = ModLogTail.Begin();
                RunReport report = SmeltScenarioSupport.Run(new SmithingConnector(), null);
                string log = logTail.Read();
                string keptLine = valuable.Name + " x1 [BLOCKED: " + SmeltBlockReason.AboveValueLimit + "]";
                ctx.Check("log.above-limit-kept", log.Contains(keptLine), "the log holds '" + keptLine + "'", BlockedLines(log));
                string countLine = "Blocked stacks: 2 of 5 (value limit " + limit + ")";
                ctx.Check("log.only-two-blocked", log.Contains(countLine), "the log holds '" + countLine + "'", BlockedLines(log));
                int smelted = SmeltScenarioSupport.SumSmelted(report);
                foreach (RunReportEntry entry in report.Entries)
                {
                    ctx.Log(entry.HeroName + ": smelted " + entry.Smelted + ", refined " + entry.Refined + ", stamina spent " + entry.StaminaSpent);
                }

                CheckSmelted(ctx, "ordinary", SmeltScenarioSupport.CountStack(roster, ordinary, null));
                CheckSmelted(ctx, "fine", SmeltScenarioSupport.CountStack(roster, ordinary, fine));
                CheckSmelted(ctx, "player-made", SmeltScenarioSupport.CountStack(roster, crafted, null));
                CheckSurvived(ctx, "locked", SmeltScenarioSupport.CountStack(roster, lockedItem, null));
                CheckSurvived(ctx, "value-limit", SmeltScenarioSupport.CountStack(roster, valuable, null));

                int weaponsAfter = SmeltScenarioSupport.CountSmeltables(roster);
                ctx.Check("weapons.drop", smelted == ToSmeltCount && weaponsBefore - weaponsAfter == smelted,
                    ToSmeltCount + " smelted, nothing else removed",
                    "smelted " + smelted + ", " + weaponsBefore + " - " + weaponsAfter + " = " + (weaponsBefore - weaponsAfter));
            }
            finally
            {
                if (craftedFlagSet)
                {
                    SmeltScenarioSupport.RestoreStep(ctx, "player-made-flag-reset", () => craftedFlagSetter.Invoke(crafted, new object[] { false }));
                }

                SmeltScenarioSupport.RestoreStep(ctx, "locks", () => viewData.SetInventoryLocks(locksBefore));
                SmeltScenarioSupport.RestoreStep(ctx, "roster", stash.Restore);
                SmeltScenarioSupport.RestoreStep(ctx, "stamina", stamina.Restore);
                SmeltScenarioSupport.RestoreStep(ctx, "mcm", () =>
                {
                    SmithingSuiteConfig.VerboseLogging = verboseBefore;
                    SmithingSuiteConfig.SmeltStaminaSharePercent = shareBefore;
                    settings.MaxSmeltValue = maxValueBefore;
                    refinePin.Restore();
                    SmithingSuiteMcmSettings.Apply();
                });
            }

            ctx.Check("restore.player-made-flag", !crafted.IsCraftedByPlayer, "False", crafted.IsCraftedByPlayer.ToString());
        }

        private static string BlockedLines(string log)
        {
            string[] lines = log.Split('\n').Where(line => line.Contains("BLOCKED") || line.Contains("Blocked stacks")).Take(6).ToArray();
            return lines.Length == 0 ? "no candidate lines appended" : string.Join(" | ", lines.Select(line => line.Trim()));
        }

        private static void CheckReason(IScenarioContext ctx, IReadOnlyList<SmeltCandidate> candidates, SmeltGuardRules rules,
            string stackKey, SmeltBlockReason expected)
        {
            SmeltCandidate candidate = candidates.FirstOrDefault(c => c.StackKey == stackKey);
            string actual = candidate == null ? "no candidate" : SmeltGuard.Evaluate(candidate, rules).ToString();
            ctx.Check("guard." + stackKey, candidate != null && actual == expected.ToString(), expected.ToString(), actual);
        }

        private static void CheckSmelted(IScenarioContext ctx, string name, int count)
        {
            ctx.Check("smelted." + name, count == 0, "0", count.ToString());
        }

        private static void CheckSurvived(IScenarioContext ctx, string name, int count)
        {
            ctx.Check("survived." + name, count == 1, "1", count.ToString());
        }
    }
}
