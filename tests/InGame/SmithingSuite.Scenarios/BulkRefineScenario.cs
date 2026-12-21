using System;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.Refinement;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Slice 16 (SPEC-SLICE16-BULK-INPUT.md AC2/AC3/AC4), refine part: on the Refine tab a real click on the vanilla
    /// <c>MainActionButtonWidget</c> refines once without a modifier, exactly 5 times with Shift held and until the stock
    /// is empty with Ctrl held. The modifier state is set through <c>ModifierKeys.Override</c> (no real keyboard). Setup: every
    /// smithing input stashed, one single-input "-> Charcoal" recipe stocked with a known number of batches, the main hero
    /// as the only smith at full stamina; the roster and stamina are restored afterwards. One screenshot: the tooltip on the
    /// main button. Not part of any rig suite list.
    /// </summary>
    public sealed class BulkRefineScenario : IScenario
    {
        private const int PlainBatches = 7;
        private const int ShiftBatches = 7;
        private const int CtrlBatches = 9;

        public string Id => "smithing.bulk-refine";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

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

                // Rig bug (2026-12-15): the first shot of a run still shows the loading screen; this one is the throwaway.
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

                crafting.Vm.ExecuteSwitchToRefinement();
                yield return ScenarioStep.Ticks(3);
                BulkScenarioSupport.CheckHintWidget(ctx, "tab", crafting);

                RefinementActionItemVM recipe = FindRecipe(crafting);
                ctx.Check("setup.recipe", recipe != null, "an available single-input '-> Charcoal' recipe", recipe == null ? "none of " + crafting.Vm.Refinement.AvailableRefinementActions.Count : "found");
                if (recipe == null)
                {
                    yield break;
                }

                Crafting.RefiningFormula formula = recipe.RefineFormula;
                ItemObject input = fixture.SmithingModel.GetCraftingMaterialItem(formula.Input1);
                int perBatch = formula.Input1Count;
                int cost = fixture.SmithingModel.GetEnergyCostForRefining(ref formula, fixture.Hero);
                ctx.Check("setup.input", input != null && perBatch > 0, "the recipe's input item and batch size resolve", input == null ? "no item" : input.StringId + " x" + perBatch);
                if (input == null || perBatch <= 0)
                {
                    yield break;
                }

                // 1. plain click: exactly vanilla, one refine (AC3).
                foreach (ScenarioStep step in Stock(ctx, fixture, crafting, input, perBatch, PlainBatches))
                {
                    yield return step;
                }

                int used = 0;
                foreach (ScenarioStep step in ClickAndCount(ctx, "plain", fixture, crafting, input, perBatch, BulkModifier.None, n => used = n))
                {
                    yield return step;
                }

                ctx.Check("plain.one-refine", used == 1, "a plain click refines exactly once", used.ToString());
                ctx.Check("plain.no-bulk-line", BulkScenarioSupport.BulkLines(logTail).Count == 0, "a plain click writes no BULK proof line",
                    BulkScenarioSupport.Describe(BulkScenarioSupport.BulkLines(logTail)));

                // 2. Shift: exactly 5 of 7 possible.
                foreach (ScenarioStep step in Stock(ctx, fixture, crafting, input, perBatch, ShiftBatches))
                {
                    yield return step;
                }

                int staminaBefore = fixture.Crafting.GetHeroCraftingStamina(fixture.Hero);
                foreach (ScenarioStep step in ClickAndCount(ctx, "shift", fixture, crafting, input, perBatch, BulkModifier.Shift, n => used = n))
                {
                    yield return step;
                }

                ctx.Check("shift.five-refines", used == 5, "Shift refines exactly 5 times (" + ShiftBatches + " possible)", used.ToString());
                int spent = staminaBefore - fixture.Crafting.GetHeroCraftingStamina(fixture.Hero);
                ctx.Check("shift.stamina", spent == 5 * cost, "stamina spent = 5 x " + cost, spent.ToString());

                // The tooltip, shown the way hover shows it; the one screenshot of this scenario.
                BulkScenarioSupport.Mixin(crafting).BulkActionHint.ExecuteBeginHint();
                yield return ScenarioStep.Ticks(5);
                foreach (ScenarioStep step in ctx.Screenshot("bulk-refine-tooltip"))
                {
                    yield return step;
                }

                BulkScenarioSupport.Mixin(crafting).BulkActionHint.ExecuteEndHint();

                // 3. Ctrl: until impossible (the stock runs out, stamina would allow more).
                foreach (ScenarioStep step in Stock(ctx, fixture, crafting, input, perBatch, CtrlBatches))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in ClickAndCount(ctx, "ctrl", fixture, crafting, input, perBatch, BulkModifier.Ctrl, n => used = n))
                {
                    yield return step;
                }

                ctx.Check("ctrl.until-empty", used == CtrlBatches, "Ctrl refines all " + CtrlBatches + " batches", used.ToString());
                int left = SmeltScenarioSupport.CountItem(fixture.Roster, input);
                ctx.Check("ctrl.stock-empty", left < perBatch, "less than one batch of the input is left", left.ToString());

                // Proof lines: one per bulk action, none for the plain click.
                List<ProofLine> lines = BulkScenarioSupport.BulkLines(logTail);
                ProofLine shiftLine = lines.FirstOrDefault(l => l.Has("mode", "shift"));
                ProofLine ctrlLine = lines.FirstOrDefault(l => l.Has("mode", "ctrl"));
                ctx.Check("proof.lines", lines.Count == 2, "exactly two BULK lines (Shift, Ctrl)", lines.Count + ": " + BulkScenarioSupport.Describe(lines));
                ctx.Check("proof.shift", shiftLine != null && shiftLine.Has("action", "refine") && shiftLine.Has("asked", "5") && shiftLine.Has("done", "5") && shiftLine.Has("stop", "cap"),
                    "BULK action=refine mode=shift asked=5 done=5 stop=cap", shiftLine == null ? "none" : shiftLine.Raw);
                ctx.Check("proof.ctrl", ctrlLine != null && ctrlLine.Has("action", "refine") && ctrlLine.Has("asked", "all") && ctrlLine.Has("done", CtrlBatches.ToString()) && ctrlLine.Has("stop", "materials"),
                    "BULK action=refine mode=ctrl asked=all done=" + CtrlBatches + " stop=materials", ctrlLine == null ? "none" : ctrlLine.Raw);

                // Slice 15 reserve: the fixture pins it to 0 above; with 5, Ctrl on a charcoal-consuming recipe stops at the reserve.
                foreach (ScenarioStep step in ReservePart(ctx, fixture, crafting, logTail))
                {
                    yield return step;
                }

                // Slice 19 Hardwood reserve: Hardwood = reserve + one batch, charcoal reserve 0; Ctrl does exactly one step and stops at the reserve.
                foreach (ScenarioStep step in HardwoodReservePart(ctx, fixture, crafting, input, perBatch, logTail))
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
                ModifierKeys.Override = null;
                BulkScenarioSupport.PopCrafting();
                fixture.Restore(ctx);
                TownFixture.LeaveTownNow();
            }
        }

        private const int ReserveSetting = 5;
        private const int ReserveSteps = 3;
        private const int HardwoodReserveSetting = 3;

        // bulk.refine-keeps-hardwood: the single-input '-> Charcoal' recipe eats Hardwood. With a Hardwood reserve of 3 and
        // 3 + one batch in the roster, Ctrl must do exactly 1 step, leave exactly 3 Hardwood and log stop=reservewood.
        private static IEnumerable<ScenarioStep> HardwoodReservePart(IScenarioContext ctx, OverviewFixture fixture, CraftingRef crafting, ItemObject hardwood, int perBatch, ModLogTail logTail)
        {
            fixture.Settings.CharcoalReserve = 0;
            fixture.Settings.HardwoodReserve = HardwoodReserveSetting;
            SmithingSuiteMcmSettings.Apply();
            fixture.Roster.AddToCounts(hardwood, HardwoodReserveSetting - SmeltScenarioSupport.CountItem(fixture.Roster, hardwood));
            foreach (ScenarioStep step in Stock(ctx, fixture, crafting, hardwood, perBatch, 1))
            {
                yield return step;
            }

            int linesBefore = BulkScenarioSupport.BulkLines(logTail).Count;
            var messages = new List<string>();
            Action<InformationMessage> capture = message => messages.Add(message.Information);
            InformationManager.DisplayMessageInternal += capture;
            try
            {
                foreach (ScenarioStep step in BulkScenarioSupport.ClickMain(ctx, "hardwood", crafting, BulkModifier.Ctrl))
                {
                    yield return step;
                }
            }
            finally
            {
                InformationManager.DisplayMessageInternal -= capture;
            }

            yield return ScenarioStep.Ticks(3);
            int left = SmeltScenarioSupport.CountItem(fixture.Roster, hardwood);
            List<ProofLine> lines = BulkScenarioSupport.BulkLines(logTail);
            ProofLine line = lines.Count > linesBefore ? lines.Last() : null;
            ctx.Check("bulk.refine-keeps-hardwood", left == HardwoodReserveSetting && line != null && line.Has("stop", "reservewood") && line.Has("done", "1"),
                "with Hardwood reserve " + HardwoodReserveSetting + ", Ctrl does 1 step, Hardwood ends at " + HardwoodReserveSetting + ", BULK stop=reservewood",
                "Hardwood " + left + ", " + (line == null ? "no new BULK line" : line.Raw));
            ctx.Check("bulk.refine-hardwood-message", messages.Any(m => m.Contains("keeping " + HardwoodReserveSetting + " Hardwood")),
                "a Hardwood reserve stop tells the player: 'keeping " + HardwoodReserveSetting + " Hardwood'", messages.Count == 0 ? "no message" : string.Join(" | ", messages));
        }

        private static int CharcoalIn(Crafting.RefiningFormula f)
        {
            return (f.Input1 == CraftingMaterials.Charcoal ? f.Input1Count : 0) + (f.Input2 == CraftingMaterials.Charcoal ? f.Input2Count : 0);
        }

        private static bool ConsumesCharcoalOnly(Crafting.RefiningFormula f)
        {
            return CharcoalIn(f) > 0 && f.Output != CraftingMaterials.Charcoal && f.Output2 != CraftingMaterials.Charcoal;
        }

        // bulk.refine-keeps-reserve: charcoal stock = reserve + 3 steps' worth, plenty of the other input; Ctrl must do exactly 3 steps,
        // leave exactly the reserve in charcoal and log stop=reserve.
        private static IEnumerable<ScenarioStep> ReservePart(IScenarioContext ctx, OverviewFixture fixture, CraftingRef crafting, ModLogTail logTail)
        {
            RefinementActionItemVM consumer = crafting.Vm.Refinement.AvailableRefinementActions.FirstOrDefault(a => ConsumesCharcoalOnly(a.RefineFormula));
            ctx.Check("reserve.recipe", consumer != null, "an available recipe that consumes charcoal and makes none", consumer == null ? "none" : "found");
            if (consumer == null)
            {
                yield break;
            }

            Crafting.RefiningFormula formula = consumer.RefineFormula;
            int perStep = CharcoalIn(formula);
            ItemObject charcoal = fixture.SmithingModel.GetCraftingMaterialItem(CraftingMaterials.Charcoal);
            fixture.Stash.Clear();
            fixture.Roster.AddToCounts(charcoal, ReserveSetting + ReserveSteps * perStep);
            foreach (KeyValuePair<CraftingMaterials, int> input in new[]
            {
                new KeyValuePair<CraftingMaterials, int>(formula.Input1, formula.Input1Count),
                new KeyValuePair<CraftingMaterials, int>(formula.Input2, formula.Input2Count)
            })
            {
                if (input.Key != CraftingMaterials.Charcoal && input.Value > 0)
                {
                    fixture.Roster.AddToCounts(fixture.SmithingModel.GetCraftingMaterialItem(input.Key), input.Value * 20);
                }
            }

            fixture.Settings.CharcoalReserve = ReserveSetting;
            SmithingSuiteMcmSettings.Apply();
            fixture.RefillStamina();
            crafting.Vm.ExecuteSwitchToSmelting();
            crafting.Vm.ExecuteSwitchToRefinement();
            yield return ScenarioStep.Ticks(2);
            crafting.Vm.Refinement.RefreshRefinementActionsList(fixture.Hero);
            RefinementActionItemVM selected = crafting.Vm.Refinement.AvailableRefinementActions.FirstOrDefault(a => ConsumesCharcoalOnly(a.RefineFormula));
            if (selected != null)
            {
                selected.ExecuteSelectAction();
            }

            yield return ScenarioStep.Ticks(3);
            ctx.Check("reserve.stock", selected != null && selected.IsEnabled && crafting.Vm.IsMainActionEnabled, "the charcoal-consuming recipe is selected and enabled",
                "selected " + (selected != null) + ", enabled " + (selected != null && selected.IsEnabled) + ", main action " + crafting.Vm.IsMainActionEnabled);

            int linesBefore = BulkScenarioSupport.BulkLines(logTail).Count;
            var messages = new List<string>();
            Action<InformationMessage> capture = message => messages.Add(message.Information);
            InformationManager.DisplayMessageInternal += capture;
            try
            {
                foreach (ScenarioStep step in BulkScenarioSupport.ClickMain(ctx, "reserve", crafting, BulkModifier.Ctrl))
                {
                    yield return step;
                }
            }
            finally
            {
                InformationManager.DisplayMessageInternal -= capture;
            }

            yield return ScenarioStep.Ticks(3);
            int left = SmeltScenarioSupport.CountItem(fixture.Roster, charcoal);
            List<ProofLine> lines = BulkScenarioSupport.BulkLines(logTail);
            ProofLine line = lines.Count > linesBefore ? lines.Last() : null;
            ctx.Check("bulk.refine-keeps-reserve", left == ReserveSetting && line != null && line.Has("stop", "reserve") && line.Has("done", ReserveSteps.ToString()),
                "with reserve " + ReserveSetting + ", Ctrl does " + ReserveSteps + " steps, charcoal ends at " + ReserveSetting + ", BULK stop=reserve",
                "charcoal " + left + ", " + (line == null ? "no new BULK line" : line.Raw));
            ctx.Check("bulk.refine-reserve-message", messages.Any(m => m.Contains("keeping " + ReserveSetting + " charcoal")),
                "a reserve stop tells the player: 'keeping " + ReserveSetting + " charcoal'", messages.Count == 0 ? "no message" : string.Join(" | ", messages));
        }

        private static RefinementActionItemVM FindRecipe(CraftingRef crafting)
        {
            return crafting.Vm.Refinement.AvailableRefinementActions.FirstOrDefault(a =>
                a.RefineFormula.Output == CraftingMaterials.Charcoal && a.RefineFormula.Input2Count == 0 && a.RefineFormula.Output2Count == 0
                && a.RefineFormula.Input1Count > 0);
        }

        // Exactly <batches> batches of the input, full stamina, the recipe selected and enabled, the screen refreshed.
        private static IEnumerable<ScenarioStep> Stock(IScenarioContext ctx, OverviewFixture fixture, CraftingRef crafting, ItemObject input, int perBatch, int batches)
        {
            fixture.Stash.Clear();
            fixture.Roster.AddToCounts(input, perBatch * batches);
            fixture.RefillStamina();
            crafting.Vm.ExecuteSwitchToSmelting();
            crafting.Vm.ExecuteSwitchToRefinement();
            yield return ScenarioStep.Ticks(2);
            crafting.Vm.Refinement.RefreshRefinementActionsList(fixture.Hero);
            RefinementActionItemVM recipe = FindRecipe(crafting);
            if (recipe != null)
            {
                recipe.ExecuteSelectAction();
            }

            yield return ScenarioStep.Ticks(3);
            ctx.Check("stock." + batches, recipe != null && recipe.IsEnabled && crafting.Vm.Refinement.CurrentSelectedAction == recipe && crafting.Vm.IsMainActionEnabled,
                batches + " batches stocked, recipe selected and enabled, main action enabled",
                "recipe " + (recipe != null) + ", enabled " + (recipe != null && recipe.IsEnabled) + ", main action " + crafting.Vm.IsMainActionEnabled);
        }

        private static IEnumerable<ScenarioStep> ClickAndCount(IScenarioContext ctx, string name, OverviewFixture fixture, CraftingRef crafting, ItemObject input,
            int perBatch, BulkModifier modifier, Action<int> setUsed)
        {
            int before = SmeltScenarioSupport.CountItem(fixture.Roster, input);
            foreach (ScenarioStep step in BulkScenarioSupport.ClickMain(ctx, name, crafting, modifier))
            {
                yield return step;
            }

            yield return ScenarioStep.Ticks(3);
            setUsed((before - SmeltScenarioSupport.CountItem(fixture.Roster, input)) / perBatch);
        }
    }
}
