using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using SmithingSuite.Config;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using SmithingSuite.UI;
using SmithingSuite.UI.Overview;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.Smelting;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.WeaponDesign;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.Localization;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;
using Path = System.IO.Path;

namespace SmithingSuite.Scenarios
{
    // The crafting-screen entry of the Smithy overview (SPEC-SLICE10 AC-E2..E5): button layout per mode, the click that
    // opens the window, the checks after the window closed, the stock/stamina refresh, closing the crafting screen.
    public sealed partial class OverviewWindowScenario
    {
        private const string WrapperId = "SmithingSuiteOverviewButtonWrapper";
        private const string HeroPopupId = "CraftingHeroPopup";

        // Rig rule (T-0627): every check of one of OUR buttons clicks through the real helper (CraftingEntry.Press ->
        // ButtonWidget.HandleClick); reading VM state for assertions stays direct. Vanilla buttons (CraftingVM.ExecuteSwitchTo*,
        // ExecuteCancel, SmeltingVM item selection) stay direct calls. The slider is a VM setter (SetSmeltShare): a drag cannot be simulated.

        // Clicks the overview's button with this id (live tree of the overview layer) and records the click as a check.
        private static IEnumerable<ScenarioStep> PressOverview(IScenarioContext ctx, string checkName, SmithyOverviewScreen screen, string id, bool requireEnabled)
        {
            Widget root = FindLayer(screen).UIContext.Root;
            var result = new ClickResult();
            foreach (ScenarioStep step in CraftingEntry.Press(root, id, requireEnabled, result))
            {
                yield return step;
            }

            ctx.Check(checkName, result.Clicked, "a real click on " + id, result.Note);
        }

        // The footer Close button; executes nothing.
        internal static IEnumerable<ScenarioStep> CloseByClick(IScenarioContext ctx, string prefix, SmithyOverviewScreen screen)
        {
            return PressOverview(ctx, prefix + ".click-close", screen, "CloseButton", true);
        }

        // Clicks the StackToggle of the given action row. The widget belonging to a row: the overview's ActionList is bound to
        // vm.Actions, so its n-th child is the widget of vm.Actions[n] (the child count is checked to be equal); the toggle is that
        // child's StackToggle descendant.
        private static IEnumerable<ScenarioStep> ClickRowToggle(IScenarioContext ctx, string checkName, SmithyOverviewScreen screen, SmithyOverviewVM vm, ActionRowVM row)
        {
            Widget list = FindLayer(screen).UIContext.Root.FindChild("ActionList", true);
            int index = vm.Actions.ToList().IndexOf(row);
            bool aligned = list != null && list.ChildCount == vm.Actions.Count && index >= 0;
            ctx.Check(checkName + "-row-widget", aligned, "ActionList has one widget child per VM action row, so the row's widget is child " + index,
                "children " + (list == null ? "none" : list.ChildCount.ToString()) + ", rows " + vm.Actions.Count + ", index " + index);
            if (!aligned)
            {
                yield break;
            }

            Widget rowWidget = list.GetChild(index);
            var result = new ClickResult();
            foreach (ScenarioStep step in CraftingEntry.Press(() => rowWidget.FindChild("StackToggle", true), "StackToggle of row " + index, true, result))
            {
                yield return step;
            }

            ctx.Check(checkName, result.Clicked, "a real click on the row's StackToggle", result.Note);
        }

        // Clicks ExecuteButton, then answers the confirmation like the player's "Yes": ExecuteRun shows a vanilla InquiryData through
        // InformationManager.ShowInquiry. The inquiry is captured from OnShowInquiry; the check asserts it was shown (IsAnyInquiryActive is not asserted, see below); the "Yes" button itself is not clicked: the inquiry's AffirmativeAction delegate is
        // invoked after HideInquiry, which is what the vanilla inquiry view does on "Yes" (check ".yes-delegate-ran").
        private static IEnumerable<ScenarioStep> RunByClick(IScenarioContext ctx, string prefix, SmithyOverviewScreen screen)
        {
            InquiryData shown = null;
            Action<InquiryData, bool, bool> capture = (data, pause, prioritize) => shown = data;
            InformationManager.OnShowInquiry += capture;
            try
            {
                foreach (ScenarioStep step in PressOverview(ctx, prefix + ".click-execute", screen, "ExecuteButton", true))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(2);
            }
            finally
            {
                InformationManager.OnShowInquiry -= capture;
            }

            ctx.Check(prefix + ".inquiry-shown", shown != null && shown.IsAffirmativeOptionShown && shown.AffirmativeAction != null,
                "clicking ExecuteButton shows the confirmation inquiry with a Yes action", shown == null ? "no inquiry shown" : "'" + shown.TitleText + "'");
            // The harness closes the dialog on its own here; DeclineByClick keeps it open for the screenshots.
            if (shown == null || shown.AffirmativeAction == null)
            {
                yield break;
            }

            InformationManager.HideInquiry();
            string failure = null;
            try
            {
                shown.AffirmativeAction();
            }
            catch (Exception ex)
            {
                failure = ex.GetType().Name + ": " + ex.Message;
            }

            // That the Yes delegate really ran the plan is proven by the callers' effect checks (stock, stamina, run count, status).
            ctx.Check(prefix + ".yes-delegate-ran", failure == null, "the inquiry's Yes delegate ran without an exception (the Yes button is not clicked)", failure ?? "ok");
            yield return ScenarioStep.Ticks(2);
        }

        // The confirmation before a run (smelting cannot be undone): its question and counts, the open dialog at 16:9 and 32:9,
        // then "No" - which must leave roster, stamina and run count as they were. The window itself is shot at 32:9 afterwards.
        // As in RunByClick the button of the dialog is not clicked: the inquiry's NegativeAction runs after HideInquiry.
        private static IEnumerable<ScenarioStep> DeclineByClick(IScenarioContext ctx, OverviewFixture fixture, SmithyOverviewScreen screen, SmithyOverviewVM vm)
        {
            string before = fixture.Snapshot();
            int runsBefore = vm.RunCount;
            int smelts;
            int refines;
            ModLogTail.ExpectedCounts(PreviewOf(vm), out smelts, out refines);
            string question = "Smelt " + smelts + (smelts > 1 ? " items" : " item") + " and refine " + refines + (refines > 1 ? " times" : " time") + "? Smelting cannot be undone.";

            InquiryData shown = null;
            Action<InquiryData, bool, bool> capture = (data, pause, prioritize) => shown = data;
            ModLogTail log = ModLogTail.Begin();
            using (DisplaySession display = ctx.Display())
            {
                InformationManager.OnShowInquiry += capture;
                ctx.HoldInquiries = true;
                try
                {
                    foreach (ScenarioStep step in PressOverview(ctx, "confirm.click-execute", screen, "ExecuteButton", true))
                    {
                        yield return step;
                    }

                    yield return ScenarioStep.Ticks(5);
                    ctx.Check("confirm.asks", shown != null && shown.IsAffirmativeOptionShown && shown.IsNegativeOptionShown && shown.Text == question,
                        "a yes/no question '" + question + "'", shown == null ? "no inquiry shown" : "'" + shown.Text + "'");
                    ctx.Check("confirm.open", InformationManager.IsAnyInquiryActive() && fixture.Snapshot() == before && vm.RunCount == runsBefore,
                        "the dialog is open and nothing has run yet", "open " + InformationManager.IsAnyInquiryActive() + ", runs " + runsBefore + " -> " + vm.RunCount);
                    foreach (ScenarioStep step in ctx.Screenshot("overview-confirm"))
                    {
                        yield return step;
                    }

                    foreach (ScenarioStep step in display.Switch(2560, 720))
                    {
                        yield return step;
                    }

                    yield return ScenarioStep.Ticks(10);
                    foreach (ScenarioStep step in ctx.Screenshot("overview-confirm-32x9"))
                    {
                        yield return step;
                    }

                    ctx.HoldInquiries = false;
                    InformationManager.HideInquiry();
                    shown?.NegativeAction?.Invoke();
                    yield return ScenarioStep.Ticks(5);
                    CheckLayout(ctx, "32x9.layout", FindLayer(screen).UIContext.Root);
                    foreach (ScenarioStep step in ctx.Screenshot("overview-32x9"))
                    {
                        yield return step;
                    }

                    foreach (ScenarioStep step in display.Restore())
                    {
                        yield return step;
                    }
                }
                finally
                {
                    ctx.HoldInquiries = false;
                    InformationManager.OnShowInquiry -= capture;
                }
            }

            List<ProofLine> lines = log.ProofLines();
            bool declined = lines.Any(l => l.Has("button", "ExecuteButton") && l.Has("result", "confirmation answered no"));
            ctx.Check("confirm.no-changes-nothing", declined && fixture.Snapshot() == before && vm.RunCount == runsBefore && !lines.Any(l => l.Tag == "RUN"),
                "'No' is logged, roster, stamina and run count are unchanged and no RUN line was written",
                "answered-no logged " + declined + ", runs " + runsBefore + " -> " + vm.RunCount + ", " + (fixture.Snapshot() == before ? "unchanged" : "changed"));
        }

        /// <summary>
        /// Opens the overview the way a player does: crafting screen up (vanilla town_smithy), the widget root captured BEFORE
        /// the click (afterwards the overview is the top screen), our button found, enabled and visible, then a real click on it
        /// (<see cref="CraftingEntry.Click"/>). The click dispatches the bound command, which may take a tick, so the wait loop
        /// polls for the overview screen with its data source and layer. Throws when the button is missing or unusable: there
        /// is no fallback to SmithyOverviewScreen.Open.
        /// </summary>
        internal static IEnumerable<ScenarioStep> OpenOverviewByClick(IScenarioContext ctx, string prefix, ScreenRef holder)
        {
            holder.Screen = null;
            var crafting = new CraftingRef();
            foreach (ScenarioStep step in CraftingEntry.Enter(ctx, prefix, crafting))
            {
                yield return step;
            }

            if (!crafting.IsUp)
            {
                throw new InvalidOperationException("OpenOverviewByClick: the crafting screen with our mixin is not up");
            }

            holder.State = OpenState.Capture();
            Widget button = crafting.Root.FindChild(CraftingEntry.ButtonId, true);
            bool ready = button != null && button.IsEnabled && button.IsRecursivelyVisible();
            ctx.Check(prefix + ".button-ready", ready, CraftingEntry.ButtonId + " exists, is enabled and visible",
                button == null ? "missing" : "enabled " + button.IsEnabled + ", visible " + button.IsRecursivelyVisible());
            if (!ready)
            {
                throw new InvalidOperationException("OpenOverviewByClick: " + CraftingEntry.ButtonId + " is not usable");
            }

            bool clicked = CraftingEntry.Click(button);
            ctx.Check(prefix + ".click", clicked, "ButtonWidget.HandleClick invoked on the button", clicked ? "ok" : "HandleClick not found");
            foreach (ScenarioStep step in WaitForScreen(holder))
            {
                yield return step;
            }
        }

        /// <summary>
        /// Appended to a "window.top" failure: whether the click reached the command (its "open attempt" lines in the log)
        /// and the last lines of the mod log as they are on disk (flushed first), so a rig run explains itself.
        /// </summary>
        private static string ClickDiagnostics()
        {
            string log;
            try
            {
                SmithingLog.Flush();
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "Mount and Blade II Bannerlord", "SmithingSuite", "smithingsuite.log");
                log = File.Exists(path)
                    ? string.Join(" | ", File.ReadAllLines(path).Reverse().Take(10).Reverse())
                    : "no log file at " + path;
            }
            catch (Exception ex)
            {
                log = "log unreadable: " + ex.Message;
            }

            // The command logs "CraftingOverviewMixin: open attempt - <status>" per attempt, so the tail names where the click ended.
            return "; log tail (open attempts are 'CraftingOverviewMixin: open attempt - ...'): " + log;
        }

        // The Esc branch of SmithyOverviewScreen.OnFrameTick calls Close(); the key cannot be injected, so call it directly.
        private static void CloseLikeEsc(SmithyOverviewScreen screen)
        {
            MethodInfo close = typeof(SmithyOverviewScreen).GetMethod("Close", BindingFlags.Instance | BindingFlags.NonPublic);
            if (close == null)
            {
                throw new InvalidOperationException("SmithyOverviewScreen.Close not found");
            }

            close.Invoke(screen, null);
        }

        // AC-E4 (after every close): only the overview is gone. The crafting screen is on top again, the game state is
        // still CraftingState and the focused layer belongs to the crafting screen (R-C1).
        private static void CheckCraftingAfterClose(IScenarioContext ctx, string prefix)
        {
            var crafting = new CraftingRef();
            CraftingEntry.Fill(crafting);
            ctx.Check(prefix + ".e4-top-crafting", crafting.Screen != null, "the crafting screen is the top screen again",
                ScreenManager.TopScreen?.GetType().Name ?? "null");
            GameState state = Game.Current.GameStateManager.ActiveState;
            ctx.Check(prefix + ".e4-state", state is CraftingState, "the game state is still CraftingState", state?.GetType().Name ?? "null");
            ScreenLayer focus = ScreenManager.FocusedLayer;
            bool inCrafting = focus != null && crafting.Screen != null && crafting.Screen.Layers.Contains(focus);
            ctx.Check(prefix + ".e4-focus", inCrafting, "FocusedLayer is one of the crafting screen's layers",
                focus == null ? "null" : focus.GetType().Name);
        }

        // AC-E2: in each mode the button exists, is visible, comes before the hero popup in the screen widget's children and
        // covers no vanilla widget (rule: CraftingEntry.OverlappingWidgets). One screenshot per mode.
        private static IEnumerable<ScenarioStep> ButtonLayoutPart(IScenarioContext ctx, CraftingRef crafting)
        {
            var modes = new List<KeyValuePair<string, Action>>
            {
                new KeyValuePair<string, Action>("smelting", crafting.Vm.ExecuteSwitchToSmelting),
                new KeyValuePair<string, Action>("forge", crafting.Vm.ExecuteSwitchToCrafting),
                new KeyValuePair<string, Action>("refine", crafting.Vm.ExecuteSwitchToRefinement)
            };

            foreach (KeyValuePair<string, Action> mode in modes)
            {
                mode.Value();
                yield return ScenarioStep.Ticks(5);

                string prefix = "e2." + mode.Key;
                Widget root = crafting.Root;
                Widget wrapper = root.FindChild(WrapperId, true);
                Widget button = root.FindChild(CraftingEntry.ButtonId, true);
                bool visible = wrapper != null && button != null && button.IsRecursivelyVisible() && button.Size.X > 0 && button.Size.Y > 0;
                ctx.Check(prefix + ".visible", visible, "button found and visible with a size, vm mode " + mode.Key,
                    button == null ? "missing" : "visible " + button.IsRecursivelyVisible() + ", size " + button.Size.X + "x" + button.Size.Y
                        + ", smelting " + crafting.Vm.IsInSmeltingMode + ", crafting " + crafting.Vm.IsInCraftingMode + ", refinement " + crafting.Vm.IsInRefinementMode);

                // Draw order: the wrapper's top-level ancestor (a child of the screen widget) sits before CraftingHeroPopup.
                Widget popup = root.FindChild(HeroPopupId, true);
                string orderDetail = "popup " + (popup == null ? "missing" : "found");
                bool ordered = false;
                if (wrapper != null && popup != null && popup.ParentWidget != null)
                {
                    Widget top = wrapper;
                    while (top.ParentWidget != null && top.ParentWidget != popup.ParentWidget)
                    {
                        top = top.ParentWidget;
                    }

                    if (top.ParentWidget == popup.ParentWidget)
                    {
                        int buttonIndex = popup.ParentWidget.GetChildIndex(top);
                        int popupIndex = popup.ParentWidget.GetChildIndex(popup);
                        ordered = buttonIndex >= 0 && buttonIndex < popupIndex;
                        orderDetail = "button index " + buttonIndex + ", popup index " + popupIndex;
                    }
                    else
                    {
                        orderDetail = "button is not below the popup's parent";
                    }
                }

                if (mode.Key == "forge")
                {
                    GeometryChecks.CheckInside(ctx, "geometry.overview-button-inside", wrapper == null ? null : wrapper.ParentWidget, wrapper);
                }

                ctx.Check(prefix + ".draw-order", ordered, "button index in the screen widget's children is lower than CraftingHeroPopup's", orderDetail);

                List<string> offenders = wrapper == null ? new List<string> { "no wrapper" } : CraftingEntry.OverlappingWidgets(root, wrapper);
                ctx.Check(prefix + ".no-overlap", offenders.Count == 0, "button rectangle overlaps no visible vanilla leaf or interactive widget",
                    offenders.Count == 0 ? "none" : string.Join("; ", offenders.Take(8)));

                foreach (ScenarioStep step in ctx.Screenshot("crafting-" + mode.Key))
                {
                    yield return step;
                }
            }

            // Back to the default mode.
            crafting.Vm.ExecuteSwitchToCrafting();
            yield return ScenarioStep.Ticks(2);
        }

        private const int RefreshStackCount = 3;
        private const string GermanLanguageId = "Deutsch";

        // PRINZIPIEN 7: the window in German, one screenshot. The window's static texts (title, headers, buttons) are resolved when
        // its view model is built, so the window is opened fresh after the language switch (the opening click is the real one).
        // The language is put back in the finally. The slider is left moved at this close, so the saved value is checked too.
        private static IEnumerable<ScenarioStep> GermanPart(IScenarioContext ctx, OverviewFixture fixture)
        {
            string original = MBTextManager.ActiveTextLanguage;
            try
            {
                bool switched = MBTextManager.ChangeLanguage(GermanLanguageId) && MBTextManager.ActiveTextLanguage == GermanLanguageId;
                ctx.Check("de.language-switched", switched, "MBTextManager.ActiveTextLanguage is " + GermanLanguageId + " while the screenshot is taken", MBTextManager.ActiveTextLanguage);
                if (!switched)
                {
                    yield break;
                }

                var holder = new ScreenRef();
                foreach (ScenarioStep step in OpenOverviewByClick(ctx, "de.window", holder))
                {
                    yield return step;
                }

                bool up = holder.Screen != null;
                ctx.Check("de.window.top", up, "SmithyOverviewScreen on top", up ? "ok" : "not up");
                if (!up)
                {
                    yield break;
                }

                SmithyOverviewVM vm = DataSource(holder.Screen);
                yield return ScenarioStep.Ticks(2);
                ctx.Check("de.texts-german", vm.ExecuteText != "Smelt and refine now" && vm.TitleText != "Smithy overview", "the window's texts are not the English ones",
                    "title '" + vm.TitleText + "', execute '" + vm.ExecuteText + "'");
                CheckLayout(ctx, "de.layout", FindLayer(holder.Screen).UIContext.Root);
                foreach (ScenarioStep step in ctx.Screenshot("overview-filled-de"))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in SliderPositionsPart(ctx, "de.slider", null, FindLayer(holder.Screen).UIContext.Root, vm))
                {
                    yield return step;
                }

                // A moved slider is stored on close, in the sandbox's .ingame.json.
                int shareBefore = vm.SmeltSharePercent;
                int share = shareBefore == 35 ? 45 : 35;
                vm.SetSmeltShare(share);
                foreach (ScenarioStep step in CloseByClick(ctx, "de.close", holder.Screen))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(2);
                string path = fixture.Sandbox.InGamePath;
                string json = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
                ctx.Check("slider.saved", Regex.IsMatch(json, "\"SmeltStaminaSharePercent\"\\s*:\\s*" + share + "\\b"),
                    "the closed window stored the share " + share + " in .ingame.json", json.Length == 0 ? "no file" : json);
                SmithingSuiteConfig.SmeltStaminaSharePercent = shareBefore;
            }
            finally
            {
                bool restored = MBTextManager.ChangeLanguage(original) && MBTextManager.ActiveTextLanguage == original;
                ctx.Check("de.restored", restored, "the language is back to " + original, MBTextManager.ActiveTextLanguage);
            }
        }


        // AC-E5 (R-C2): in smelting mode the stack the plan will smelt is selected BEFORE the window opens; after "Smelt and
        // refine now" and the close the crafting view model shows the new stock and stamina and holds no stale selection.
        private static IEnumerable<ScenarioStep> RefreshPart(IScenarioContext ctx, OverviewFixture fixture)
        {
            try
            {
                foreach (ScenarioStep step in RefreshBody(ctx, fixture))
                {
                    yield return step;
                }
            }
            finally
            {
                // Also on the early exits of the body: no overview window left on top, and back to the starting stock and full
                // stamina, so the following parts plan from the same state as before. The crafting screen itself stays up
                // for the later parts and is closed once at the end of the scenario (CloseCrafting).
                SmithyOverviewScreen.CloseIfOpen();
                fixture.Stash.Clear();
                fixture.AddInputs();
                fixture.RefillStamina();
            }

            yield return ScenarioStep.Ticks(1);
        }

        private static IEnumerable<ScenarioStep> RefreshBody(IScenarioContext ctx, OverviewFixture fixture)
        {
            // A small stack, so the plan smelts ALL of it: the stack then leaves the roster and the R-C2 clear of the stale
            // selection is really exercised (the finally of RefreshPart puts the full stock back).
            fixture.Roster.AddToCounts(fixture.Weapon, -(OverviewFixture.WeaponCount - RefreshStackCount));
            var crafting = new CraftingRef();
            foreach (ScenarioStep step in CraftingEntry.Enter(ctx, "refresh", crafting))
            {
                yield return step;
            }

            if (!crafting.IsUp)
            {
                yield break;
            }

            var vm = crafting.Vm;
            vm.ExecuteSwitchToSmelting();
            yield return ScenarioStep.Ticks(3);
            SmeltingItemVM stack = vm.Smelting.SmeltableItemList.FirstOrDefault(i => i.EquipmentElement.Item == fixture.Weapon);
            ctx.Check("refresh.stack-listed", stack != null, fixture.Weapon.StringId + " is in the smelting list", stack == null ? "missing" : stack.NumOfItems + " items");
            if (stack == null)
            {
                yield break;
            }

            stack.ExecuteSelection();
            yield return ScenarioStep.Ticks(1);
            ctx.Check("refresh.selected", ReferenceEquals(vm.Smelting.CurrentSelectedItem, stack), "the stack is the selected smelting item before the window opens",
                ReferenceEquals(vm.Smelting.CurrentSelectedItem, stack) ? "selected" : vm.Smelting.CurrentSelectedItem == null ? "none" : "other item");

            int[] materialsBefore = vm.PlayerCurrentMaterials.Select(m => m.ResourceAmount).ToArray();
            int stackBefore = stack.NumOfItems;
            float[] staminaBefore = vm.AvailableCharactersForSmithing.Select(e => e.CurrentStamina).ToArray();
            int rosterBefore = fixture.Roster.GetItemNumber(fixture.Weapon);

            var holder = new ScreenRef();
            foreach (ScenarioStep step in OpenOverviewByClick(ctx, "refresh.window", holder))
            {
                yield return step;
            }

            bool up = holder.Screen != null;
            ctx.Check("refresh.window.top", up, "SmithyOverviewScreen on top", up ? "ok" : "not up");
            if (!up)
            {
                yield break;
            }

            SmithyOverviewVM overview = DataSource(holder.Screen);
            yield return ScenarioStep.Ticks(2);
            RunPreview shownPlan = PreviewOf(overview);
            string weaponKey = shownPlan == null ? null : shownPlan.Before.Candidates.Where(c => c.ItemId == fixture.Weapon.StringId).Select(c => c.StackKey).FirstOrDefault();
            int plannedOfStack = shownPlan == null || weaponKey == null ? -1
                : shownPlan.Smelt.Actions.Concat(shownPlan.Rest.Actions).Count(a => a.StackKey == weaponKey);
            ctx.Check("refresh.stack-fully-planned", plannedOfStack == rosterBefore, "every item of the selected stack is planned for smelting, so the run empties the stack",
                "planned " + plannedOfStack + " of " + rosterBefore);
            ctx.Check("refresh.can-execute", overview.CanExecute, "the window can run its plan", "CanExecute " + overview.CanExecute);
            if (!overview.CanExecute)
            {
                foreach (ScenarioStep step in CloseByClick(ctx, "refresh.cannot-run", holder.Screen))
                {
                    yield return step;
                }

                yield break;
            }

            foreach (ScenarioStep step in RunByClick(ctx, "refresh.run", holder.Screen))
            {
                yield return step;
            }

            int rosterAfter = fixture.Roster.GetItemNumber(fixture.Weapon);
            ctx.Check("refresh.ran", rosterAfter < rosterBefore, "the run smelted from the selected stack in the party roster", rosterBefore + " -> " + rosterAfter);

            foreach (ScenarioStep step in CloseByClick(ctx, "refresh.close", holder.Screen))
            {
                yield return step;
            }

            yield return ScenarioStep.Ticks(2);
            CheckAfterClose(ctx, "refresh.close", holder.State);

            // The crafting view model after the close (same instance, refreshed by the mixin).
            CraftingEntry.Fill(crafting);
            ctx.Check("refresh.same-vm", crafting.Vm != null && ReferenceEquals(crafting.Vm, vm), "the crafting view model is the one from before", crafting.Vm == null ? "none" : "ok");

            var wrong = new List<string>();
            foreach (var material in vm.PlayerCurrentMaterials)
            {
                int live = fixture.Roster.GetItemNumber(material.ResourceItem);
                if (material.ResourceAmount != live)
                {
                    wrong.Add(material.ResourceMaterial + " " + material.ResourceAmount + " vs " + live);
                }
            }

            ctx.Check("refresh.materials", wrong.Count == 0 && vm.PlayerCurrentMaterials.Count > 0, "every PlayerCurrentMaterials amount equals the party roster count",
                wrong.Count == 0 ? vm.PlayerCurrentMaterials.Count + " materials equal" : string.Join("; ", wrong));

            var staminaWrong = new List<string>();
            foreach (CraftingAvailableHeroItemVM entry in vm.AvailableCharactersForSmithing)
            {
                int live = fixture.Crafting.GetHeroCraftingStamina(entry.Hero);
                int percent = entry.MaxStamina > 0 ? (int)(entry.CurrentStamina / entry.MaxStamina * 100f) : 0;
                if (entry.CurrentStamina != live || entry.StaminaPercentage == null || !entry.StaminaPercentage.Contains(percent.ToString()))
                {
                    staminaWrong.Add(entry.Hero.Name + " " + entry.CurrentStamina + " (" + entry.StaminaPercentage + ") vs " + live);
                }
            }

            ctx.Check("refresh.stamina", staminaWrong.Count == 0 && vm.AvailableCharactersForSmithing.Count > 0, "every smith entry's stamina value and percentage text equal the campaign value",
                staminaWrong.Count == 0 ? vm.AvailableCharactersForSmithing.Count + " smiths equal" : string.Join("; ", staminaWrong));

            SmeltingItemVM stackAfter = vm.Smelting.SmeltableItemList.FirstOrDefault(i => i.EquipmentElement.Item == fixture.Weapon);
            ctx.Check("refresh.stack-updated", stackAfter == null || stackAfter.NumOfItems < stackBefore, "the smelted stack is gone from the smelting list or its count dropped",
                stackAfter == null ? "gone" : stackBefore + " -> " + stackAfter.NumOfItems);
            ctx.Check("refresh.stack-gone", stackAfter == null, "the fully smelted stack is gone from the smelting list", stackAfter == null ? "gone" : stackAfter.NumOfItems + " left");

            SmeltingItemVM selected = vm.Smelting.CurrentSelectedItem;
            bool exercised = stackAfter == null;
            if (!exercised)
            {
                ctx.Log("refresh.no-stale-selection: the selected stack survived the run - the R-C2 clear was NOT exercised");
            }

            ctx.Check("refresh.no-stale-selection", selected == null || vm.Smelting.SmeltableItemList.Contains(selected),
                exercised ? "the selected stack left the roster, so CurrentSelectedItem is null (R-C2 clear exercised)" : "CurrentSelectedItem is null or a member of the list (R-C2 clear NOT exercised: the stack survived)",
                selected == null ? "null" : "member");

            ctx.Check("refresh.stamina-changed", !vm.AvailableCharactersForSmithing.Select(e => e.CurrentStamina).SequenceEqual(staminaBefore), "at least one smith's stamina in the crafting view model changed",
                string.Join(",", staminaBefore) + " -> " + string.Join(",", vm.AvailableCharactersForSmithing.Select(e => e.CurrentStamina)));

            int[] materialsAfter = vm.PlayerCurrentMaterials.Select(m => m.ResourceAmount).ToArray();
            bool changed = !materialsBefore.SequenceEqual(materialsAfter);
            ctx.Check("refresh.changed", changed, "at least one material amount changed", string.Join(",", materialsBefore) + " -> " + string.Join(",", materialsAfter));
        }

        // Leaves the crafting screen the way the player does (Cancel), back on the map state with the town menu.
        private static IEnumerable<ScenarioStep> CloseCrafting(IScenarioContext ctx, CraftingRef crafting)
        {
            CraftingEntry.Fill(crafting);
            if (crafting.Vm == null)
            {
                ctx.Check("cleanup.crafting-closed", false, "the crafting screen is still up at the end", "top " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
                yield break;
            }

            crafting.Vm.ExecuteCancel();
            for (int tick = 0; tick < CraftingEntry.WaitTicks && !(Game.Current.GameStateManager.ActiveState is MapState); tick++)
            {
                yield return ScenarioStep.Ticks(1);
            }

            bool onMap = Game.Current.GameStateManager.ActiveState is MapState;
            ctx.Check("cleanup.crafting-closed", onMap, "MapState active after closing the crafting screen",
                Game.Current.GameStateManager.ActiveState?.GetType().Name ?? "null");
        }
    }
}
