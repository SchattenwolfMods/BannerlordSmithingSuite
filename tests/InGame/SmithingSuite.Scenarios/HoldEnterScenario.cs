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
    /// Holding Enter on the smithing screen repeats forging only. The key state is set through <c>ConfirmKey.Override</c> and
    /// real ticks drive <c>HoldEnterController</c>; since no real key is pressed, vanilla's release action is called the way
    /// the screen calls it (<c>CraftingVM.ExecuteConfirm</c>) right after the simulated release.
    /// Parts: (1) a short press is exactly one vanilla smelt; (2) a long hold on the Smelt tab repeats nothing and asks nothing:
    /// the release does vanilla's one smelt; (3) the same on the Refine tab; (4) with the expert setting HoldEnterRepeat off a
    /// hold on the Forge tab does nothing; (5) the first craft hold asks once after the release (the one screenshot,
    /// <c>hold-enter-craft-confirm</c>), then a hold crafts the same design again and again, every result popup confirmed
    /// automatically, and stops on materials without asking again. HOLD proof lines for the craft runs only.
    /// Setup: <see cref="OverviewFixture"/> (inputs stashed, main hero the only smith); crafted weapons, session flags, the hold
    /// setting, stamina and roster are restored. Suite SMHOLD.
    /// </summary>
    public sealed class HoldEnterScenario : IScenario
    {
        private const int SmeltStock = 12;
        private const int CharcoalStock = 30;
        private const int RefineBatches = 9;
        private const int ShortPressMs = 150;
        // One craft in the hold that is released mid-repeat, the rest (at least two intervals) in the hold that runs out of materials.
        private const int CraftsTotal = 4;
        private const int SettleWaitTicks = 4;
        private const double LongHoldSeconds = 1.5;

        // Vanilla CraftingVM.HaveEnergy: an action is allowed while stamina > 10.
        private const int StaminaFloor = 10;

        // At most about 3 per second: 333 ms apart, less a frame or two of tick grid; building each result popup may add to it.
        private const double IntervalMinMs = 250;
        private const double IntervalMaxMs = 700;
        private const double ThresholdMinMs = 360;
        private const double ThresholdMaxMs = 700;

        public string Id => "smithing.hold-enter";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            var key = new SimulatedConfirmKey();
            bool smeltConfirmedBefore = SmithingSession.BulkSmeltConfirmed;
            bool craftConfirmedBefore = SmithingSession.HoldCraftConfirmed;
            bool holdSettingBefore = true;
            var cleanup = new CraftCleanup();
            var capture = new Capture();
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                holdSettingBefore = SmithingSuiteConfig.HoldEnterRepeat;
                SmithingSuiteConfig.HoldEnterRepeat = true;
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

                // 1. Short press: exactly one vanilla smelt, no HOLD line.
                int stock = Count(fixture, weapon);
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

                // 2. Long hold on the Smelt tab: no repeat, no question; the release is vanilla's one smelt.
                SelectSmelt(crafting, weapon);
                yield return ScenarioStep.Ticks(2);
                foreach (ScenarioStep step in SingleActionPart(ctx, "smelt", crafting, key, controller, logTail, capture, () => Count(fixture, weapon), 1))
                {
                    yield return step;
                }

                // 3. Long hold on the Refine tab: the same.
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
                    foreach (ScenarioStep step in SingleActionPart(ctx, "refine", crafting, key, controller, logTail, capture,
                        () => SmeltScenarioSupport.CountItem(fixture.Roster, refineInput), batch))
                    {
                        yield return step;
                    }
                }

                // 4 and 5. Forging: nothing with the setting off, else it asks once after the release, then repeats the same design until the materials run out.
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
                if (fixture.Settings != null)
                {
                    SmeltScenarioSupport.RestoreStep(ctx, "hold-setting", () => SmithingSuiteConfig.HoldEnterRepeat = holdSettingBefore);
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

        // A long hold on a tab where Enter does not repeat. The phase and the main action state are sampled on every tick of the
        // hold (a hold run would force the button off), then vanilla's release action is called as the screen calls it and must
        // do exactly its one action.
        private static IEnumerable<ScenarioStep> SingleActionPart(IScenarioContext ctx, string name, CraftingRef crafting, SimulatedConfirmKey key,
            HoldEnterController controller, ModLogTail logTail, Capture capture, Func<int> stock, int perAction)
        {
            int before = stock();
            int holdLines = HoldLines(logTail).Count;
            HoldRun runBefore = controller.LastRun;
            bool enabledBefore = crafting.Vm.IsMainActionEnabled;
            capture.Reset();
            var held = new HoldSample();
            foreach (ScenarioStep step in HoldSampled(crafting, key, controller, held))
            {
                yield return step;
            }

            int duringHold = before - stock();
            var release = crafting.Vm.ExecuteConfirm();
            yield return ScenarioStep.Ticks(SettleWaitTicks);
            int used = before - stock();
            ctx.Check(name + ".hold-no-repeat", held.Ignored && duringHold == 0 && controller.LastRun == runBefore,
                "a " + LongHoldSeconds + " s hold on the " + name + " tab starts no run: nothing happens while the key is down",
                "ignored by the controller " + held.Ignored + ", used while held " + duringHold + ", new run " + (controller.LastRun != runBefore) + ", " + held);
            ctx.Check(name + ".hold-one-action", release.isMainActionExecuted && used == perAction,
                "the release does vanilla's one " + name + ", no more", "vanilla main action " + release.isMainActionExecuted + ", used " + used + " of " + perAction);
            ctx.Check(name + ".hold-not-suppressed", enabledBefore && held.Ticks > 0 && held.ForcedOff == 0,
                "the main action stays enabled on every tick of the hold", "enabled before " + enabledBefore + ", " + held);
            ctx.Check(name + ".hold-silent", capture.Count == 0 && HoldLines(logTail).Count == holdLines, "no question and no HOLD line",
                capture.Count + " inquiries, " + Describe(HoldLines(logTail)));
        }

        // The expert setting off: a hold on the Forge tab does not reach the controller at all.
        private static IEnumerable<ScenarioStep> ToggleOffPart(IScenarioContext ctx, OverviewFixture fixture, CraftingRef crafting, SimulatedConfirmKey key,
            HoldEnterController controller, ModLogTail logTail, Capture capture)
        {
            SmithingSuiteConfig.HoldEnterRepeat = false;
            Dictionary<ItemObject, int> rosterBefore = RosterCounts(fixture);
            int holdLines = HoldLines(logTail).Count;
            capture.Reset();
            var held = new HoldSample();
            foreach (ScenarioStep step in HoldSampled(crafting, key, controller, held))
            {
                yield return step;
            }

            yield return ScenarioStep.Ticks(SettleWaitTicks);
            SmithingSuiteConfig.HoldEnterRepeat = true;

            ctx.Check("toggle-off.nothing", !held.Ignored && held.ForcedOff == 0 && capture.Count == 0 && HoldLines(logTail).Count == holdLines
                    && NewItems(fixture, rosterBefore).Count == 0,
                "with HoldEnterRepeat off a " + LongHoldSeconds + " s hold on the Forge tab crafts nothing, asks nothing and writes no HOLD line",
                held + ", " + capture.Count + " inquiries, crafted " + Describe(NewItems(fixture, rosterBefore)));
        }

        private static IEnumerable<ScenarioStep> HoldSampled(CraftingRef crafting, SimulatedConfirmKey key, HoldEnterController controller, HoldSample sample)
        {
            Stopwatch clock = Stopwatch.StartNew();
            key.IsDown = true;
            try
            {
                while (clock.Elapsed.TotalSeconds < LongHoldSeconds)
                {
                    yield return ScenarioStep.Ticks(1);
                    sample.Ticks++;
                    sample.Ignored |= controller.Phase == HoldPhase.Ignored;
                    if (!crafting.Vm.IsMainActionEnabled)
                    {
                        sample.ForcedOff++;
                    }
                }
            }
            finally
            {
                key.IsDown = false;
            }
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

            foreach (ScenarioStep step in ToggleOffPart(ctx, fixture, crafting, key, controller, logTail, capture))
            {
                yield return step;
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
            ctx.Check("craft.threshold", trace.StepMs.Count > 0 && trace.StepMs[0] >= ThresholdMinMs && trace.StepMs[0] <= ThresholdMaxMs,
                "the first repeat comes after about " + HoldRepeat.ThresholdMs + " ms held", trace.StepMs.Count == 0 ? "no step" : trace.StepMs[0] + " ms");
            double interval = trace.MeanIntervalMs();
            ctx.Check("craft.rate", interval >= IntervalMinMs && interval <= IntervalMaxMs,
                "repeats about 3 per second (" + HoldRepeat.IntervalMs + " ms apart)", interval.ToString("0") + " ms mean over " + trace.StepMs.Count + " steps: " + string.Join(",", trace.StepMs));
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

        private sealed class HoldSample
        {
            public bool Ignored;
            public int Ticks;
            public int ForcedOff;

            public override string ToString()
            {
                return "button forced off on " + ForcedOff + " of " + Ticks + " ticks";
            }
        }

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
