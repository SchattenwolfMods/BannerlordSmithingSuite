using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using SmithingSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.Refinement;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.Smelting;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Slice 18 (SPEC-SLICE18-HOLD-ENTER.md AC2): holding Enter on the smithing screen. The key state is set through
    /// <c>ConfirmKey.Override</c> and real ticks drive <c>HoldEnterController</c>; since no real key is pressed, vanilla's release
    /// action is called the way the screen calls it (<c>CraftingVM.ExecuteConfirm</c>) right after the simulated release.
    /// Parts: (1) a fresh session's smelt hold asks the Slice 16 question after the release and smelts nothing; (2) a short press
    /// is exactly one vanilla smelt; (3) a smelt hold repeats about 3 per second after the 400 ms threshold, stops on release,
    /// and vanilla's release action adds nothing; a smelt hold with a stack left out in the overview selected smelts nothing; (4) the same for refining; (5) the first craft hold asks once after the
    /// release (the one screenshot, <c>hold-enter-craft-confirm</c>), then a hold crafts the same design again and again, every
    /// result popup confirmed automatically, and stops on materials without asking again. HOLD proof lines for every run.
    /// Setup: <see cref="OverviewFixture"/> (inputs stashed, main hero the only smith); crafted weapons, session flags, MCM value,
    /// stamina and roster are restored. Suite SMHOLD.
    /// </summary>
    public sealed class HoldEnterScenario : IScenario
    {
        private const int SmeltStock = 12;
        private const int FineStock = 3;
        private const int CharcoalStock = 30;
        private const int RefineBatches = 9;
        private const int Repeats = 4;
        private const int ShortPressMs = 150;
        // One craft in the hold that is released mid-repeat, the rest in the hold that runs out of materials.
        private const int CraftsTotal = 3;
        private const int SettleWaitTicks = 4;
        private const double ToggleOffHoldSeconds = 1.5;

        // Vanilla CraftingVM.HaveEnergy: an action is allowed while stamina > 10.
        private const int StaminaFloor = 10;

        // About 3 per second: 333 ms apart; the tick grid and the polling add up to a frame or two on either side.
        private const double IntervalMinMs = 250;
        private const double IntervalMaxMs = 430;
        private const double ThresholdMinMs = 360;
        private const double ThresholdMaxMs = 700;

        public string Id => "smithing.hold-enter";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            var key = new SimulatedConfirmKey();
            bool smeltConfirmedBefore = SmithingSession.BulkSmeltConfirmed;
            bool craftConfirmedBefore = SmithingSession.HoldCraftConfirmed;
            var leftOutBefore = new HashSet<string>(SmithingSession.ExcludedStacks);
            bool holdSettingBefore = true;
            var cleanup = new CraftCleanup();
            var capture = new Capture();
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                holdSettingBefore = fixture.Settings.HoldEnterRepeat;
                fixture.Settings.HoldEnterRepeat = true;
                SmithingSuiteMcmSettings.Apply();
                SmithingSession.BulkSmeltConfirmed = false;
                SmithingSession.HoldCraftConfirmed = false;
                ConfirmKey.Override = key;
                capture.Attach();
                ModLogTail logTail = ModLogTail.Begin();

                Settlement town = TownFixture.FindTown(TownFixture.IsAtPeaceWithPlayer);
                if (town == null)
                {
                    throw new InvalidOperationException("no town that is not besieged, has no map event and is not at war with the player");
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                ItemObject weapon = fixture.Weapon;
                fixture.Roster.AddToCounts(weapon, SmeltStock);
                fixture.Roster.AddToCounts(DefaultItems.Charcoal, CharcoalStock);
                fixture.RefillStamina();
                yield return ScenarioStep.Ticks(5);

                var crafting = new CraftingRef();
                foreach (ScenarioStep step in CraftingEntry.Enter(ctx, "crafting", crafting))
                {
                    yield return step;
                }

                if (!crafting.IsUp)
                {
                    yield break;
                }

                // The key is seen up for a few ticks: the controller arms (a key held at attach is ignored).
                yield return ScenarioStep.Ticks(3);
                HoldEnterController controller = HoldEnterController.Active;
                ctx.Check("setup.controller", controller != null && controller.Phase == HoldPhase.Idle,
                    "a hold controller is attached to the crafting screen and armed", controller == null ? "none" : controller.Phase.ToString());
                if (controller == null)
                {
                    yield break;
                }

                crafting.Vm.ExecuteSwitchToSmelting();
                crafting.Vm.Smelting.RefreshList();
                SmeltingItemVM plain = SelectSmelt(crafting, weapon);
                yield return ScenarioStep.Ticks(3);
                ctx.Check("setup.smelt-selected", plain != null && crafting.Vm.IsMainActionEnabled, "the weapon stack is selected and the main action enabled",
                    "stack " + (plain != null) + ", main action " + crafting.Vm.IsMainActionEnabled);
                if (plain == null)
                {
                    yield break;
                }

                // 1. Fresh session: a smelt hold asks the Slice 16 question after the release, and smelts nothing itself.
                int stock = Count(fixture, weapon);
                foreach (ScenarioStep step in Hold(key, () => controller.Phase == HoldPhase.Stopped, 2.0, new HoldTrace(controller)))
                {
                    yield return step;
                }

                yield return ScenarioStep.Until(() => capture.Count > 0, 3.0, "the smelt question after the release");
                ctx.Check("smelt-ask.after-release", capture.Count == 1 && capture.Data != null && capture.Data.Text.Contains(plain.Name) && capture.Data.AffirmativeAction != null,
                    "after the release one Slice 16 smelt question names the item", capture.Count + " inquiries, " + (capture.Data == null ? "none" : capture.Data.Text));
                ctx.Check("smelt-ask.nothing-smelted", Count(fixture, weapon) == stock, "the asking hold smelts nothing", Count(fixture, weapon) + " of " + stock);
                if (capture.Data == null || capture.Data.AffirmativeAction == null)
                {
                    yield break;
                }

                Answer(capture.Data.AffirmativeAction);
                ctx.Check("smelt-ask.flag", SmithingSession.BulkSmeltConfirmed, "Yes arms the Slice 16 once-per-session smelt flag", SmithingSession.BulkSmeltConfirmed.ToString());
                ctx.Check("smelt-ask.hold-again", capture.Messages.Any(m => m.Contains("Hold Enter again")), "Yes tells the player to hold Enter again",
                    string.Join(" | ", capture.Messages));
                capture.Reset();
                yield return ScenarioStep.Ticks(2);

                // 2. Short press: exactly one vanilla smelt, no HOLD line.
                SelectSmelt(crafting, weapon);
                yield return ScenarioStep.Ticks(2);
                stock = Count(fixture, weapon);
                int holdLines = HoldLines(logTail).Count;
                HoldRun runBefore = controller.LastRun;
                foreach (ScenarioStep step in Hold(key, () => false, ShortPressMs / 1000.0, new HoldTrace(controller)))
                {
                    yield return step;
                }

                var shortConfirm = crafting.Vm.ExecuteConfirm();
                yield return ScenarioStep.Ticks(SettleWaitTicks);
                ctx.Check("short-press.one-action", shortConfirm.isMainActionExecuted && Count(fixture, weapon) == stock - 1 && controller.LastRun == runBefore,
                    "a " + ShortPressMs + " ms press leaves the key to vanilla: its release smelts exactly one, no hold run",
                    "vanilla main action " + shortConfirm.isMainActionExecuted + ", smelted " + (stock - Count(fixture, weapon)) + ", new run " + (controller.LastRun != runBefore));
                ctx.Check("short-press.no-hold-line", HoldLines(logTail).Count == holdLines, "a short press writes no HOLD line", Describe(HoldLines(logTail)));

                // 3. Smelt hold: repeats about 3 per second, stops on release; vanilla's release action adds nothing.
                SelectSmelt(crafting, weapon);
                yield return ScenarioStep.Ticks(2);
                foreach (ScenarioStep step in RepeatPart(ctx, "smelt", crafting, key, controller, logTail, () => Count(fixture, weapon), 1))
                {
                    yield return step;
                }

                // 3b. Toggle off (AC3): a 1.5 s hold is exactly vanilla - one action on the release, no HOLD line, no suppression.
                foreach (ScenarioStep step in ToggleOffPart(ctx, fixture, crafting, key, logTail, weapon))
                {
                    yield return step;
                }

                // 3c. An unlocked stack left out in the overview selected: the hold smelts nothing, neither itself nor through vanilla's release action.
                foreach (ScenarioStep step in ProtectedPart(ctx, fixture, crafting, key, controller, logTail, capture, weapon))
                {
                    yield return step;
                }

                // 4. Refine hold: the same on the Refine tab.
                RefinementActionItemVM recipe = null;
                ItemObject input = null;
                int perBatch = 0;
                fixture.Stash.Clear();
                crafting.Vm.ExecuteSwitchToRefinement();
                yield return ScenarioStep.Ticks(2);
                recipe = FindCharcoalRecipe(crafting);
                if (recipe != null)
                {
                    Crafting.RefiningFormula formula = recipe.RefineFormula;
                    input = fixture.SmithingModel.GetCraftingMaterialItem(formula.Input1);
                    perBatch = formula.Input1Count;
                }

                ctx.Check("setup.recipe", recipe != null && input != null && perBatch > 0, "an available single-input '-> Charcoal' recipe",
                    recipe == null ? "none of " + crafting.Vm.Refinement.AvailableRefinementActions.Count : (input == null ? "no input item" : input.StringId + " x" + perBatch));
                if (recipe != null && input != null && perBatch > 0)
                {
                    fixture.Roster.AddToCounts(input, perBatch * RefineBatches);
                    fixture.RefillStamina();
                    crafting.Vm.ExecuteSwitchToSmelting();
                    crafting.Vm.ExecuteSwitchToRefinement();
                    yield return ScenarioStep.Ticks(2);
                    crafting.Vm.Refinement.RefreshRefinementActionsList(fixture.Hero);
                    recipe = FindCharcoalRecipe(crafting);
                    if (recipe != null)
                    {
                        recipe.ExecuteSelectAction();
                    }

                    yield return ScenarioStep.Ticks(3);
                    ctx.Check("setup.refine-selected", recipe != null && crafting.Vm.IsMainActionEnabled, "the recipe is selected and the main action enabled",
                        "recipe " + (recipe != null) + ", main action " + crafting.Vm.IsMainActionEnabled);
                    ItemObject refineInput = input;
                    int batch = perBatch;
                    foreach (ScenarioStep step in RepeatPart(ctx, "refine", crafting, key, controller, logTail,
                        () => SmeltScenarioSupport.CountItem(fixture.Roster, refineInput), batch))
                    {
                        yield return step;
                    }
                }

                // 5. Crafting: asks once after the release, then repeats the same design until the materials run out.
                foreach (ScenarioStep step in CraftPart(ctx, fixture, crafting, key, controller, logTail, capture, cleanup))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in BulkScenarioSupport.CloseCrafting(ctx, crafting))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }
            }
            finally
            {
                key.IsDown = false;
                ConfirmKey.Override = null;
                capture.Detach();
                InformationManager.HideInquiry();
                BulkScenarioSupport.PopCrafting();
                SmithingSession.BulkSmeltConfirmed = smeltConfirmedBefore;
                SmithingSession.HoldCraftConfirmed = craftConfirmedBefore;
                SmithingSession.ExcludedStacks.IntersectWith(leftOutBefore);
                if (fixture.Settings != null)
                {
                    SmeltScenarioSupport.RestoreStep(ctx, "hold-setting", () =>
                    {
                        fixture.Settings.HoldEnterRepeat = holdSettingBefore;
                        SmithingSuiteMcmSettings.Apply();
                    });
                }

                if (fixture.Roster != null && cleanup.RosterBefore != null)
                {
                    // Everything crafted since the snapshot, also when a check aborted the scenario mid-hold.
                    SmeltScenarioSupport.RestoreStep(ctx, "crafted", () =>
                    {
                        foreach (KeyValuePair<ItemObject, int> entry in NewItems(fixture, cleanup.RosterBefore))
                        {
                            fixture.Roster.AddToCounts(entry.Key, -entry.Value);
                        }
                    });
                }

                fixture.Restore(ctx);
                TownFixture.LeaveTownNow();
            }
        }

        // A hold of at least Repeats steps on the current tab: first step at the threshold, about 3 per second, stop=release,
        // vanilla's release action (called right after the simulated release, before the controller's next tick) does nothing.
        private static IEnumerable<ScenarioStep> RepeatPart(IScenarioContext ctx, string name, CraftingRef crafting, SimulatedConfirmKey key,
            HoldEnterController controller, ModLogTail logTail, Func<int> stock, int perStep)
        {
            int before = stock();
            int linesBefore = HoldLines(logTail).Count;
            var trace = new HoldTrace(controller);
            foreach (ScenarioStep step in Hold(key, () => trace.Run != null && trace.Run.Done >= Repeats, 4.0, trace))
            {
                yield return step;
            }

            // Vanilla's release action in both tick orders: screen before the mod (same frame), then mod before the screen.
            var releaseConfirm = crafting.Vm.ExecuteConfirm();
            yield return ScenarioStep.Ticks(1);
            var laterConfirm = crafting.Vm.ExecuteConfirm();
            int afterRelease = stock();
            yield return ScenarioStep.Ticks(SettleWaitTicks);
            HoldRun run = trace.Run;
            int used = (before - stock()) / perStep;
            ctx.Check(name + ".release-suppressed-next-tick", !laterConfirm.isConfirmSuccessful,
                "vanilla's release action one controller tick after the release also does nothing",
                "ExecuteConfirm " + laterConfirm.isConfirmSuccessful + "/" + laterConfirm.isMainActionExecuted);

            ctx.Check(name + ".repeated", run != null && run.Done >= Repeats && used == run.Done,
                "holding Enter repeats the action (at least " + Repeats + "), each repeat a real one",
                run == null ? "no run" : "done " + run.Done + ", used " + used + (trace.TimedOut ? ", timed out" : string.Empty));
            ctx.Check(name + ".stop-release", run != null && run.Stop == BulkStop.Release, "the run ends with the release", run == null ? "no run" : run.Stop.ToString());
            ctx.Check(name + ".release-suppressed", !releaseConfirm.isConfirmSuccessful && afterRelease == stock() && used == (run == null ? -1 : run.Done),
                "vanilla's release action after a hold does nothing (no extra, unchecked action)",
                "ExecuteConfirm " + releaseConfirm.isConfirmSuccessful + "/" + releaseConfirm.isMainActionExecuted + ", stock after release " + afterRelease + ", now " + stock());
            ctx.Check(name + ".threshold", trace.StepMs.Count > 0 && trace.StepMs[0] >= ThresholdMinMs && trace.StepMs[0] <= ThresholdMaxMs,
                "the first repeat comes after about " + HoldRepeat.ThresholdMs + " ms held", trace.StepMs.Count == 0 ? "no step" : trace.StepMs[0] + " ms");
            double interval = trace.MeanIntervalMs();
            ctx.Check(name + ".rate", interval >= IntervalMinMs && interval <= IntervalMaxMs,
                "repeats about 3 per second (" + HoldRepeat.IntervalMs + " ms apart)", interval.ToString("0") + " ms mean over " + trace.StepMs.Count + " steps: " + string.Join(",", trace.StepMs));
            ctx.Check(name + ".button-restored", crafting.Vm.IsMainActionEnabled, "after the settle ticks vanilla's main button state is back (enabled, stock left)",
                crafting.Vm.IsMainActionEnabled.ToString());

            List<ProofLine> lines = HoldLines(logTail);
            ProofLine line = lines.Count > linesBefore ? lines.Last() : null;
            ctx.Check(name + ".proof", line != null && line.Has("action", name) && line.Has("stop", "release") && run != null && line.Has("done", run.Done.ToString()),
                "HOLD action=" + name + " done=" + (run == null ? "?" : run.Done.ToString()) + " stop=release", line == null ? "no new HOLD line" : line.Raw);
        }

        // AC3: with "Hold Enter to repeat" off, a long hold of the simulated key leaves Enter to vanilla. The main action state is
        // sampled on every tick of the hold (the mod's suppression would force it false), then vanilla's release action is
        // called as the screen calls it and must do exactly its one smelt. The toggle is switched back on afterwards (the
        // finally block of Run restores the starting value too).
        private static IEnumerable<ScenarioStep> ToggleOffPart(IScenarioContext ctx, OverviewFixture fixture, CraftingRef crafting, SimulatedConfirmKey key,
            ModLogTail logTail, ItemObject weapon)
        {
            fixture.Settings.HoldEnterRepeat = false;
            SmithingSuiteMcmSettings.Apply();
            SelectSmelt(crafting, weapon);
            yield return ScenarioStep.Ticks(2);
            int stock = Count(fixture, weapon);
            int holdLines = HoldLines(logTail).Count;
            bool enabledBefore = crafting.Vm.IsMainActionEnabled;
            int ticks = 0;
            int forcedOff = 0;
            Stopwatch clock = Stopwatch.StartNew();
            key.IsDown = true;
            try
            {
                while (clock.Elapsed.TotalSeconds < ToggleOffHoldSeconds)
                {
                    yield return ScenarioStep.Ticks(1);
                    ticks++;
                    if (!crafting.Vm.IsMainActionEnabled)
                    {
                        forcedOff++;
                    }
                }
            }
            finally
            {
                key.IsDown = false;
            }

            var release = crafting.Vm.ExecuteConfirm();
            yield return ScenarioStep.Ticks(SettleWaitTicks);
            int smelted = stock - Count(fixture, weapon);
            fixture.Settings.HoldEnterRepeat = true;
            SmithingSuiteMcmSettings.Apply();

            ctx.Check("toggle-off.one-action", release.isMainActionExecuted && smelted == 1,
                "with the toggle off a " + ToggleOffHoldSeconds + " s hold smelts nothing itself; vanilla's release action smelts exactly 1",
                "held " + clock.ElapsedMilliseconds + " ms over " + ticks + " ticks, vanilla main action " + release.isMainActionExecuted + ", smelted " + smelted);
            ctx.Check("toggle-off.no-hold-line", HoldLines(logTail).Count == holdLines, "with the toggle off the hold writes no HOLD line", Describe(HoldLines(logTail)));
            ctx.Check("toggle-off.not-suppressed", enabledBefore && ticks > 0 && forcedOff == 0,
                "the main action stays enabled on every tick of the hold (never forced off)",
                "enabled before " + enabledBefore + ", forced off on " + forcedOff + " of " + ticks + " ticks");
        }

        private static IEnumerable<ScenarioStep> ProtectedPart(IScenarioContext ctx, OverviewFixture fixture, CraftingRef crafting, SimulatedConfirmKey key,
            HoldEnterController controller, ModLogTail logTail, Capture capture, ItemObject weapon)
        {
            ItemModifier fine = SmeltScenarioSupport.FindFineModifier();
            ctx.Check("protected.setup-fine", fine != null, "a Fine item modifier exists", fine == null ? "none" : fine.StringId);
            if (fine == null)
            {
                yield break;
            }

            // Quality protects nothing; this stack is kept because the player unticked it in the overview.
            string leftOutKey = SmeltScenarioSupport.LockKey(weapon, fine);
            SmithingSession.ExcludedStacks.Add(leftOutKey);
            fixture.Roster.AddToCounts(new EquipmentElement(weapon, fine), FineStock);
            fixture.RefillStamina();
            crafting.Vm.ExecuteSwitchToRefinement();
            crafting.Vm.ExecuteSwitchToSmelting();
            crafting.Vm.Smelting.RefreshList();
            SmeltingItemVM stack = SelectSmelt(crafting, weapon, fine);
            yield return ScenarioStep.Ticks(3);
            ctx.Check("protected.setup", stack != null && !stack.IsLocked && crafting.Vm.Smelting.CurrentSelectedItem == stack && crafting.Vm.IsMainActionEnabled,
                "the left-out stack is selected and the main action enabled",
                "stack " + (stack != null) + ", locked " + (stack != null && stack.IsLocked) + ", main action " + crafting.Vm.IsMainActionEnabled);
            if (stack != null)
            {
                int plain = Count(fixture, weapon);
                int linesBefore = HoldLines(logTail).Count;
                capture.Reset();
                foreach (ScenarioStep step in Hold(key, () => controller.Phase == HoldPhase.Stopped, 2.0, new HoldTrace(controller)))
                {
                    yield return step;
                }

                var release = crafting.Vm.ExecuteConfirm();
                yield return ScenarioStep.Ticks(SettleWaitTicks);
                int fineLeft = SmeltScenarioSupport.CountStack(fixture.Roster, weapon, fine);
                ctx.Check("protected.nothing-smelted", fineLeft == FineStock && Count(fixture, weapon) == plain && !release.isConfirmSuccessful,
                    "holding Enter with the left-out stack selected smelts nothing, and vanilla's release action does nothing",
                    "fine " + fineLeft + " of " + FineStock + ", plain " + Count(fixture, weapon) + " of " + plain + ", ExecuteConfirm " + release.isConfirmSuccessful);
                ctx.Check("protected.message", capture.Count == 0 && capture.Messages.Any(m => m.Contains("Nothing to smelt")),
                    "the player is told there is nothing to smelt, with no question", capture.Count + " inquiries, " + string.Join(" | ", capture.Messages));
                List<ProofLine> lines = HoldLines(logTail);
                ProofLine line = lines.Count > linesBefore ? lines.Last() : null;
                ctx.Check("protected.proof", line != null && line.Has("action", "smelt") && line.Has("done", "0") && line.Has("stop", "items"),
                    "HOLD action=smelt done=0 stop=items", line == null ? "no new HOLD line" : line.Raw);
                capture.Reset();
            }

            fixture.Roster.AddToCounts(new EquipmentElement(weapon, fine), -SmeltScenarioSupport.CountStack(fixture.Roster, weapon, fine));
            SmithingSession.ExcludedStacks.Remove(leftOutKey);
            crafting.Vm.Smelting.RefreshList();
        }

        private static IEnumerable<ScenarioStep> CraftPart(IScenarioContext ctx, OverviewFixture fixture, CraftingRef crafting, SimulatedConfirmKey key,
            HoldEnterController controller, ModLogTail logTail, Capture capture, CraftCleanup cleanup)
        {
            crafting.Vm.ExecuteSwitchToCrafting();
            yield return ScenarioStep.Ticks(3);
            CraftingVM vm = crafting.Vm;
            ctx.Check("craft.setup-tab", vm.IsInCraftingMode && !vm.WeaponDesign.IsInOrderMode && !vm.WeaponDesign.IsInFinalCraftingStage,
                "the crafting tab is open in free-build mode with no result popup",
                "crafting " + vm.IsInCraftingMode + ", order mode " + vm.WeaponDesign.IsInOrderMode + ", final stage " + vm.WeaponDesign.IsInFinalCraftingStage);
            if (!vm.IsInCraftingMode || vm.WeaponDesign.IsInOrderMode)
            {
                yield break;
            }

            // Materials for exactly CraftsTotal crafts (one hold released after a craft, one hold until the materials run
            // out); stamina for more, so materials end it.
            CraftingState state = Game.Current.GameStateManager.ActiveState as CraftingState;
            ItemObject design = state == null ? null : state.CraftingLogic.GetCurrentCraftedItemObject();
            int energy = design == null ? 0 : fixture.SmithingModel.GetEnergyCostForSmithing(design, fixture.Hero);
            fixture.Crafting.SetHeroCraftingStamina(fixture.Hero, Math.Max(fixture.Crafting.GetHeroCraftingStamina(fixture.Hero), StaminaFloor + 1 + (CraftsTotal + 1) * energy));
            var costs = new List<string>();
            foreach (CraftingResourceItemVM material in vm.PlayerCurrentMaterials)
            {
                int cost = -material.ResourceChangeAmount;
                ItemObject item = string.IsNullOrEmpty(material.ResourceItemStringId) ? null : MBObjectManager.Instance.GetObject<ItemObject>(material.ResourceItemStringId);
                if (cost > 0 && item != null)
                {
                    int have = SmeltScenarioSupport.CountItem(fixture.Roster, item);
                    fixture.Roster.AddToCounts(item, CraftsTotal * cost - have);
                    costs.Add(item.StringId + " " + cost);
                }
            }

            // Vanilla's private UpdateAll: materials bar, costs and main-action state after the roster change.
            MethodInfo updateAll = typeof(CraftingVM).GetMethod("UpdateAll", BindingFlags.Instance | BindingFlags.NonPublic);
            ctx.Check("craft.setup-update-all", updateAll != null, "CraftingVM.UpdateAll resolves", updateAll != null ? "ok" : "missing");
            if (updateAll != null)
            {
                updateAll.Invoke(vm, null);
            }

            yield return ScenarioStep.Ticks(3);
            int stamina = fixture.Crafting.GetHeroCraftingStamina(fixture.Hero);
            ctx.Check("craft.setup", design != null && energy > 0 && costs.Count > 0 && vm.IsMainActionEnabled && stamina - CraftsTotal * energy > StaminaFloor,
                "materials for exactly " + CraftsTotal + " crafts, stamina for more, main action enabled",
                "design " + (design == null ? "none" : design.Name.ToString()) + ", energy " + energy + ", costs [" + string.Join(", ", costs) + "], stamina " + stamina
                + ", main action " + vm.IsMainActionEnabled);
            if (!vm.IsMainActionEnabled || costs.Count == 0)
            {
                yield break;
            }

            // The first craft hold: no craft, the question after the release (the one screenshot).
            // Snapshot before any craft hold: the finally block removes whatever was crafted, also after an abort mid-hold.
            Dictionary<ItemObject, int> rosterBefore = RosterCounts(fixture);
            cleanup.RosterBefore = rosterBefore;
            capture.Reset();
            foreach (ScenarioStep step in Hold(key, () => controller.Phase == HoldPhase.Stopped, 2.0, new HoldTrace(controller)))
            {
                yield return step;
            }

            ctx.Check("craft-ask.not-while-held", capture.Count == 0, "no question while Enter is still held (its release would answer it)", capture.Count + " inquiries");
            yield return ScenarioStep.Until(() => capture.Count > 0, 3.0, "the craft question after the release");
            foreach (ScenarioStep step in ctx.Screenshot("hold-enter-craft-confirm"))
            {
                yield return step;
            }

            InquiryData shown = capture.Data;
            string designName = state.CraftingLogic.CurrentCraftingTemplate.TemplateName.ToString();
            ctx.Check("craft-ask.shown-once", capture.Count == 1 && shown != null && shown.AffirmativeAction != null && shown.Text.Contains(designName),
                "after the release one question names the design ('" + designName + "')", capture.Count + " inquiries, " + (shown == null ? "none" : shown.Text));
            ctx.Check("craft-ask.nothing-crafted", NewItems(fixture, rosterBefore).Count == 0, "the asking hold crafts nothing", Describe(NewItems(fixture, rosterBefore)));
            if (shown == null || shown.AffirmativeAction == null)
            {
                yield break;
            }

            Answer(shown.AffirmativeAction);
            ctx.Check("craft-ask.flag", SmithingSession.HoldCraftConfirmed, "Yes arms the once-per-session craft flag", SmithingSession.HoldCraftConfirmed.ToString());
            capture.Reset();
            yield return ScenarioStep.Ticks(SettleWaitTicks);

            int popupsBefore = controller.AutoConfirmedPopups;

            // A craft hold released while it repeats: vanilla's release action (both tick orders) crafts nothing extra.
            var released = new HoldTrace(controller);
            foreach (ScenarioStep step in Hold(key, () => released.Run != null && released.Run.Done >= 1, 3.0, released))
            {
                yield return step;
            }

            var releaseConfirm = vm.ExecuteConfirm();
            yield return ScenarioStep.Ticks(1);
            var laterConfirm = vm.ExecuteConfirm();
            yield return ScenarioStep.Ticks(SettleWaitTicks);
            HoldRun releasedRun = released.Run;
            int madeByRelease = NewItems(fixture, rosterBefore).Values.Sum();
            ctx.Check("craft.release-suppressed",
                releasedRun != null && releasedRun.Done >= 1 && releasedRun.Stop == BulkStop.Release && madeByRelease == releasedRun.Done
                    && !releaseConfirm.isConfirmSuccessful && !laterConfirm.isConfirmSuccessful,
                "a craft hold released mid-repeat stops with release, and vanilla's release action (same frame and one tick later) crafts nothing extra",
                (releasedRun == null ? "no run" : "done " + releasedRun.Done + ", stop " + releasedRun.Stop) + ", in roster " + madeByRelease
                + ", ExecuteConfirm " + releaseConfirm.isConfirmSuccessful + " / " + laterConfirm.isConfirmSuccessful);
            int remaining = CraftsTotal - madeByRelease;

            // The craft hold: repeats until the materials run out, popups confirmed, no second question.
            int linesBefore = HoldLines(logTail).Count;
            var trace = new HoldTrace(controller);
            foreach (ScenarioStep step in Hold(key, () => trace.Run != null && trace.Run.IsOver, 2.0 + CraftsTotal, trace))
            {
                yield return step;
            }

            yield return ScenarioStep.Ticks(SettleWaitTicks);
            HoldRun run = trace.Run;
            Dictionary<ItemObject, int> made = NewItems(fixture, rosterBefore);
            int madeCount = made.Values.Sum();
            List<string> designs = made.Keys.Select(DesignKey).Distinct().ToList();
            ctx.Check("craft.repeated", run != null && remaining > 0 && run.Done == remaining && madeCount == CraftsTotal,
                "the hold crafts the remaining " + remaining + " weapons, one per repeat (" + CraftsTotal + " in all)",
                (run == null ? "no run" : "done " + run.Done) + ", in roster " + madeCount);
            ctx.Check("craft.stop-materials", run != null && run.Stop == BulkStop.Materials, "it stops when the materials run out", run == null ? "no run" : run.Stop.ToString());
            ctx.Check("craft.same-design", madeCount > 0 && designs.Count == 1, "every crafted weapon has the same design", string.Join(" | ", designs));
            ctx.Check("craft.popups-auto-confirmed", controller.AutoConfirmedPopups - popupsBefore == madeCount && !vm.WeaponDesign.IsInFinalCraftingStage,
                "every result popup was confirmed automatically, none is left open",
                "confirmed " + (controller.AutoConfirmedPopups - popupsBefore) + " of " + madeCount + ", final stage " + vm.WeaponDesign.IsInFinalCraftingStage);
            ctx.Check("craft.asked-once", capture.Count == 0, "the second craft hold asks nothing", capture.Count + " inquiries");

            // Documentation check: Slice 17's "Refine missing" button binds only Command.Click and the hold calls only
            // ExecuteMainAction, so this cannot fail by construction; it records the absence in the run result.
            List<ProofLine> designRuns = logTail.ProofLines("RUN").Where(l => l.Has("source", "design-missing")).ToList();
            ctx.Check("craft.no-refine-missing", designRuns.Count == 0,
                "documentation check (true by construction): holding Enter on the Forge tab writes no 'Refine missing' run", Describe(designRuns));

            List<ProofLine> lines = HoldLines(logTail);
            ProofLine line = lines.Count > linesBefore ? lines.Last() : null;
            ctx.Check("craft.proof", line != null && line.Has("action", "craft") && line.Has("stop", "materials") && line.Has("done", remaining.ToString()),
                "HOLD action=craft done=" + remaining + " stop=materials", line == null ? "no new HOLD line" : line.Raw);
        }

        // ----- the simulated key -----

        /// <summary>The steps of the run a hold started, with the time each was first seen (ms after the press).</summary>
        private sealed class HoldTrace
        {
            private readonly HoldEnterController _controller;
            private readonly HoldRun _before;

            public HoldTrace(HoldEnterController controller)
            {
                _controller = controller;
                _before = controller.LastRun;
            }

            public readonly List<long> StepMs = new List<long>();

            public bool TimedOut;

            public HoldRun Run => _controller.LastRun == _before ? null : _controller.LastRun;

            public void Observe(long elapsedMs)
            {
                HoldRun run = Run;
                while (run != null && StepMs.Count < run.Done)
                {
                    StepMs.Add(elapsedMs);
                }
            }

            public double MeanIntervalMs()
            {
                return StepMs.Count < 2 ? 0 : (StepMs[StepMs.Count - 1] - StepMs[0]) / (double)(StepMs.Count - 1);
            }
        }

        /// <summary>Presses the simulated key, lets real ticks run until <paramref name="until"/> or the time limit, then releases it.</summary>
        private static IEnumerable<ScenarioStep> Hold(SimulatedConfirmKey key, Func<bool> until, double maxSeconds, HoldTrace trace)
        {
            Stopwatch clock = Stopwatch.StartNew();
            key.IsDown = true;
            try
            {
                while (!until() && clock.Elapsed.TotalSeconds < maxSeconds)
                {
                    yield return ScenarioStep.Ticks(1);
                    trace.Observe(clock.ElapsedMilliseconds);
                }

                trace.TimedOut = !until();
            }
            finally
            {
                key.IsDown = false;
            }
        }

        // ----- helpers -----

        /// <summary>The roster before the first craft hold; the finally block removes every weapon crafted since.</summary>
        private sealed class CraftCleanup
        {
            public Dictionary<ItemObject, int> RosterBefore;
        }

        private sealed class Capture
        {
            private Action<InquiryData, bool, bool> _inquiries;
            private Action<InformationMessage> _messages;

            public InquiryData Data;
            public int Count;
            public readonly List<string> Messages = new List<string>();

            public void Attach()
            {
                _inquiries = (data, pause, prioritize) =>
                {
                    Data = data;
                    Count++;
                };
                _messages = message => Messages.Add(message.Information);
                InformationManager.OnShowInquiry += _inquiries;
                InformationManager.DisplayMessageInternal += _messages;
            }

            public void Detach()
            {
                if (_inquiries != null)
                {
                    InformationManager.OnShowInquiry -= _inquiries;
                    InformationManager.DisplayMessageInternal -= _messages;
                    _inquiries = null;
                }
            }

            public void Reset()
            {
                Data = null;
                Count = 0;
                Messages.Clear();
            }
        }

        private static void Answer(Action yes)
        {
            InformationManager.HideInquiry();
            yes();
        }

        private static int Count(OverviewFixture fixture, ItemObject item)
        {
            return SmeltScenarioSupport.CountStack(fixture.Roster, item, null);
        }

        private static SmeltingItemVM SelectSmelt(CraftingRef crafting, ItemObject item, ItemModifier modifier = null)
        {
            SmeltingItemVM stack = crafting.Vm.Smelting.SmeltableItemList.FirstOrDefault(i =>
                i.EquipmentElement.Item == item && i.EquipmentElement.ItemModifier == modifier);
            if (stack != null)
            {
                stack.ExecuteSelection();
            }

            return stack;
        }

        private static RefinementActionItemVM FindCharcoalRecipe(CraftingRef crafting)
        {
            return crafting.Vm.Refinement.AvailableRefinementActions.FirstOrDefault(a =>
                a.RefineFormula.Output == CraftingMaterials.Charcoal && a.RefineFormula.Input2Count == 0 && a.RefineFormula.Output2Count == 0
                && a.RefineFormula.Input1Count > 0);
        }

        private static List<ProofLine> HoldLines(ModLogTail tail)
        {
            return tail.ProofLines("HOLD");
        }

        private static string Describe(IEnumerable<ProofLine> lines)
        {
            return string.Join(" | ", lines.Select(l => l.Raw).Take(4));
        }

        private static string Describe(Dictionary<ItemObject, int> items)
        {
            return items.Count == 0 ? "none" : string.Join(", ", items.Select(e => e.Key.StringId + " x" + e.Value));
        }

        private static Dictionary<ItemObject, int> RosterCounts(OverviewFixture fixture)
        {
            var counts = new Dictionary<ItemObject, int>();
            for (int i = 0; i < fixture.Roster.Count; i++)
            {
                ItemRosterElement element = fixture.Roster[i];
                ItemObject item = element.EquipmentElement.Item;
                if (item != null)
                {
                    int have;
                    counts.TryGetValue(item, out have);
                    counts[item] = have + element.Amount;
                }
            }

            return counts;
        }

        /// <summary>Weapons whose count grew since <paramref name="before"/> (crafted ones), with the growth.</summary>
        private static Dictionary<ItemObject, int> NewItems(OverviewFixture fixture, Dictionary<ItemObject, int> before)
        {
            var grown = new Dictionary<ItemObject, int>();
            foreach (KeyValuePair<ItemObject, int> entry in RosterCounts(fixture))
            {
                int had;
                before.TryGetValue(entry.Key, out had);
                if (entry.Key.WeaponDesign != null && entry.Value > had)
                {
                    grown[entry.Key] = entry.Value - had;
                }
            }

            return grown;
        }

        private static string DesignKey(ItemObject item)
        {
            WeaponDesign design = item.WeaponDesign;
            return design == null || design.UsedPieces == null
                ? "none"
                : design.Template.StringId + ":" + string.Join("/", design.UsedPieces.Select(p => p.CraftingPiece == null ? "-" : p.CraftingPiece.StringId + "@" + p.ScalePercentage));
        }
    }
}
