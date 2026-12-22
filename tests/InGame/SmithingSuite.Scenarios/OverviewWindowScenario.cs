using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using SmithingSuite.UI.Overview;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.Library;
using TaleWorlds.ObjectSystem;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-6a (AC11, structure) and SPEC-SLICE10 AC-E2..E5: puts the main party into a town, opens the crafting screen
    /// through vanilla's "town_smithy" option, checks our "Smithy overview" button in all three modes (found, visible,
    /// before the hero popup in draw order, covering no vanilla widget; screenshots crafting-smelting/-forge/-refine)
    /// and opens the overview window like a player: a real widget click (ButtonWidget.HandleClick) on the button, with the
    /// real connector and trace. Then walks the live Gauntlet
    /// widget tree and checks the sections, the 9 material rows, the smith list and the Execute
    /// button state and takes screenshots; closing through the VM's close command must execute nothing (roster and
    /// stamina snapshot identical). With an empty plan the Execute button must be disabled. After each
    /// close the O3 checks of SPEC-SLICE8-UI run (the town menu, the time mode, the date and the
    /// focused layer are as before opening) and the E4 checks (the crafting screen is on top again, the game state is still
    /// CraftingState, the focused layer is one of its layers). One opening closes through the VM's close command (the Close
    /// button), one through the screen's Close() as the Esc branch of its frame tick calls it (the key itself is not injected).
    /// A smelting part (AC-E5) selects the stack in the crafting screen, smelts it in the window and checks the crafting
    /// view model shows the new stock and stamina after the close. The crafting state is popped and the party leaves the town in the finally block.
    /// </summary>
    public sealed partial class OverviewWindowScenario : IScenario
    {
        private const int ScreenWaitTicks = 60;
        private const int MaterialRowCount = 9;
        private const int CleanupLoopCap = 5;
        private const string AutoOptionId = "smithingsuite_auto";

        private static readonly string[] WidgetIds =
        {
            "SmithyOverviewRoot", "OverviewTitle", "OverviewTitleHint", "OverviewFrame", "OverviewHeader", "SmithSection", "SmithList", "ActionSection", "ActionList",
            "OverviewSlider", "SmeltShareSlider", "MaterialPanel", "MaterialRows", "BlockedPanel", "BlockedHeader", "BlockedToggle", "BlockedField", "BlockedList",
            "StatusLine", "ReplanButton", "ExecuteButton", "CloseButton"
        };

        public string Id => "smithing.overview-window";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                // Proof log: only what this scenario writes counts (checked at the end, CheckProofLog).
                ModLogTail logTail = ModLogTail.Begin();
                int clickStart = CraftingEntry.Clicks.Count;

                Settlement town = TownFixture.FindTown(TownFixture.IsAtPeaceWithPlayer);
                if (town == null)
                {
                    throw new InvalidOperationException("no town that is not besieged, has no map event and is not at war with the player");
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                fixture.AddInputs();
                yield return ScenarioStep.Ticks(1);
                string before = fixture.Snapshot();

                // Rig bug (2026-12-15): the first shot of a run still shows the loading screen, so take
                // a throwaway shot first. Remove once the rig fixes it.
                foreach (ScenarioStep step in ctx.Screenshot("warmup"))
                {
                    yield return step;
                }

                // The smithing option state (T-0624, slice 9 step 0). No town-menu shot here: the rig copies at most 20 shots
                // per run and smithing.auto-run takes the same menu.
                yield return ScenarioStep.Ticks(5);

                CheckSmithingOptions(ctx);

                // The crafting screen, opened through vanilla's town_smithy option; it stays open for all parts.
                var crafting = new CraftingRef();
                foreach (ScenarioStep step in CraftingEntry.Enter(ctx, "crafting", crafting))
                {
                    yield return step;
                }

                if (!crafting.IsUp)
                {
                    yield break;
                }

                // AC-E2: the button in all three modes.
                foreach (ScenarioStep step in ButtonLayoutPart(ctx, crafting))
                {
                    yield return step;
                }

                // Part 1: a non-empty plan, opened by clicking the button on the crafting screen.
                var holder1 = new ScreenRef();
                foreach (ScenarioStep step in OpenOverviewByClick(ctx, "window", holder1))
                {
                    yield return step;
                }

                OpenState openState1 = holder1.State;
                SmithyOverviewScreen screen = holder1.Screen;
                bool up = screen != null;
                ctx.Check("window.top", up, "SmithyOverviewScreen on top with a data source and a Gauntlet layer",
                    up ? "ok" : "not up after " + ScreenWaitTicks + " ticks, top screen: " + (ScreenManager.TopScreen?.GetType().Name ?? "null") + ClickDiagnostics());
                if (!up)
                {
                    yield break;
                }

                SmithyOverviewVM vm = DataSource(screen);
                Widget root = FindLayer(screen).UIContext.Root;
                // One extra tick so the data bindings have created the list rows.
                yield return ScenarioStep.Ticks(2);
                ctx.Check("window.in-town", ReferenceEquals(Settlement.CurrentSettlement, town), "main party is in " + town.StringId,
                    Settlement.CurrentSettlement == null ? "no settlement" : Settlement.CurrentSettlement.StringId);

                var missing = new List<string>();
                foreach (string id in WidgetIds)
                {
                    if (root.FindChild(id, true) == null)
                    {
                        missing.Add(id);
                    }
                }

                ctx.Check("window.widgets", missing.Count == 0, "all " + WidgetIds.Length + " section/button widgets exist",
                    missing.Count == 0 ? "ok" : "missing: " + string.Join(", ", missing));

                Widget overviewFrame = root.FindChild("OverviewContainer", true);
                GeometryChecks.CheckInside(ctx, "geometry.overview-window-inside", overviewFrame);
                GeometryChecks.CheckWithin(ctx, "geometry.overview-frame-in-screen", overviewFrame, root);

                Widget materials = root.FindChild("MaterialRows", true);
                int materialRows = materials == null ? -1 : materials.ChildCount;
                ctx.Check("window.material-rows", materialRows == MaterialRowCount, "MaterialRows has " + MaterialRowCount + " children",
                    materialRows.ToString());

                Widget smithList = root.FindChild("SmithList", true);
                int smithRows = smithList == null ? -1 : smithList.ChildCount;
                ctx.Check("window.smith-rows", smithRows >= 1, "SmithList has >= 1 row", smithRows.ToString());

                // The plan must really be non-empty, else "Execute enabled" proves nothing.
                int planned = vm.Actions.Count;
                ctx.Check("window.plan-non-empty", planned > 0, "VM lists > 0 planned actions for the stocked roster", planned.ToString());
                Widget execute = root.FindChild("ExecuteButton", true);
                ctx.Check("window.execute-enabled", planned > 0 && vm.CanExecute && execute != null && execute.IsEnabled,
                    "CanExecute and ExecuteButton.IsEnabled with a non-empty plan",
                    "CanExecute " + vm.CanExecute + ", widget " + (execute == null ? "missing" : execute.IsEnabled.ToString()));

                CheckTexts(ctx, vm);
                CheckExplainHint(ctx, root, vm);
                CheckLayout(ctx, "layout", root);
                ctx.Check("window.reasons-filled", vm.Reasons.All(r => !string.IsNullOrEmpty(r.Text)), "every reason line is non-empty", vm.Reasons.Count + " lines");

                CheckBlockedPanel(ctx, root, vm);
                CheckPreparationRow(ctx, root, vm);
                foreach (ScenarioStep step in BlockedToggleCheck(ctx, root, vm, screen))
                {
                    yield return step;
                }


                foreach (ScenarioStep step in ctx.Screenshot("overview-filled"))
                {
                    yield return step;
                }

                // AC-S1: the smelting-share slider re-plans and writes the MCM setting; the original value is restored.
                foreach (ScenarioStep step in SliderPart(ctx, root, vm))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in SliderPositionsPart(ctx, "slider", string.Empty, root, vm))
                {
                    yield return step;
                }

                // Close via the footer Close button: executes nothing.
                foreach (ScenarioStep step in CloseByClick(ctx, "close", screen, false))
                {
                    yield return step;
                }

                yield return ScenarioStep.Ticks(2);
                bool gone = !(ScreenManager.TopScreen is SmithyOverviewScreen);
                ctx.Check("close.screen-gone", gone, "no SmithyOverviewScreen on top after the Close button click",
                    gone ? "ok" : "still on top");
                CheckAfterClose(ctx, "close", openState1);
                string afterClose = fixture.Snapshot();
                ctx.Check("close.executes-nothing", afterClose == before, "roster and stamina identical to before opening",
                    afterClose == before ? "identical" : "before " + before + " / after " + afterClose);

                // PRINZIPIEN 7: the same window in German, once.
                foreach (ScenarioStep step in GermanPart(ctx))
                {
                    yield return step;
                }

                // Part 1a (AC-E5): the crafting screen shows the new stock and stamina after a run in the window.
                foreach (ScenarioStep step in RefreshPart(ctx, fixture))
                {
                    yield return step;
                }

                // Part 1b: leave the weapon stack out, re-plan, execute exactly that plan.
                foreach (ScenarioStep step in LeftOutPart(ctx, fixture))
                {
                    yield return step;
                }

                // Part 2: an empty plan (no smeltables, no materials) disables Execute.
                fixture.RefillStamina();
                fixture.Stash.Clear();
                ctx.Check("empty.setup", fixture.Stash.CountLeft() == 0, "0 smithing inputs left", fixture.Stash.CountLeft().ToString());
                var holder2 = new ScreenRef();
                foreach (ScenarioStep step in OpenOverviewByClick(ctx, "empty.window", holder2))
                {
                    yield return step;
                }

                OpenState openState2 = holder2.State;
                SmithyOverviewScreen emptyScreen = holder2.Screen;
                bool emptyUp = emptyScreen != null;
                ctx.Check("empty.window.top", emptyUp, "SmithyOverviewScreen on top again", emptyUp ? "ok" : "not up");
                if (emptyUp)
                {
                    SmithyOverviewVM emptyVm = DataSource(emptyScreen);
                    yield return ScenarioStep.Ticks(2);
                    Widget emptyExecute = FindLayer(emptyScreen).UIContext.Root.FindChild("ExecuteButton", true);
                    ctx.Check("empty.plan-empty", emptyVm.Actions.Count == 0, "VM lists 0 planned actions", emptyVm.Actions.Count.ToString());
                    ctx.Check("empty.execute-disabled", emptyExecute != null && emptyVm.Actions.Count == 0 && !emptyVm.CanExecute && !emptyExecute.IsEnabled,
                        "CanExecute false and ExecuteButton disabled with an empty plan",
                        "CanExecute " + emptyVm.CanExecute + ", widget " + (emptyExecute == null ? "missing" : emptyExecute.IsEnabled.ToString()));
                    CheckTexts(ctx, emptyVm);
                    CheckLayout(ctx, "empty.layout", FindLayer(emptyScreen).UIContext.Root);
                    ctx.Check("empty.status", emptyVm.StatusText == "Nothing to do right now.", "status line reads 'Nothing to do right now.'", emptyVm.StatusText);
                    ctx.Check("empty.reasons", emptyVm.Reasons.Count >= 1, ">= 1 reason line below the status line", emptyVm.Reasons.Count.ToString());
                    ctx.Check("empty.no-stamina-reason", !emptyVm.Reasons.Any(r => MentionsStamina(r.Text)), "no reason line mentions stamina (the smith has full stamina)",
                        string.Join(" | ", emptyVm.Reasons.Select(r => r.Text)));
                    foreach (ScenarioStep step in ctx.Screenshot("overview-empty"))
                    {
                        yield return step;
                    }

                    // The corner close (X) button, once per scenario; the footer one is used everywhere else.
                    foreach (ScenarioStep step in CloseByClick(ctx, "empty.close", emptyScreen, true))
                    {
                        yield return step;
                    }

                    yield return ScenarioStep.Ticks(2);
                    CheckAfterClose(ctx, "empty.close", openState2);
                }

                // Part 3: the owner's empty state - full stamina, Hardwood 1, nothing else.
                foreach (ScenarioStep step in HardwoodPart(ctx, fixture))
                {
                    yield return step;
                }

                CheckProofLog(ctx, logTail, CraftingEntry.Clicks.Skip(clickStart).ToList());

                foreach (ScenarioStep step in CloseCrafting(ctx, crafting))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }

                bool outside = PlayerEncounter.Current == null && MobileParty.MainParty.CurrentSettlement == null;
                ctx.Check("cleanup.left-town", outside, "no encounter and no current settlement after leaving",
                    outside ? "ok" : "still in " + (MobileParty.MainParty.CurrentSettlement?.StringId ?? "encounter"));
            }
            finally
            {
                // Pop synchronously so no layer outlives the scenario, whatever failed above (capped: a pop that does nothing must not hang the rig).
                for (int pops = 0; pops < CleanupLoopCap && ScreenManager.TopScreen is SmithyOverviewScreen; pops++)
                {
                    ScreenManager.PopScreen();
                }

                // A confirmation a failed step left open must not survive the scenario.
                InformationManager.HideInquiry();

                // Then the crafting state, so the town menu is back before the party leaves.
                for (int pops = 0; pops < CleanupLoopCap && Game.Current.GameStateManager.ActiveState is CraftingState; pops++)
                {
                    Game.Current.GameStateManager.PopState();
                }

                SmithingSession.Reset();
                fixture.Restore(ctx);
                TownFixture.LeaveTownNow();
            }
        }

        // The live town menu must hold exactly one smithingsuite_ option: "smithingsuite_auto", shown,
        // directly after vanilla's "town_smithy" (SPEC-SLICE9-OVERVIEW-UX D5).
        private static void CheckSmithingOptions(IScenarioContext ctx)
        {
            MenuContext context = Campaign.Current.CurrentMenuContext;
            GameMenu menu = context == null ? null : context.GameMenu;
            if (menu == null)
            {
                ctx.Check("menu.smithing-options", false, "exactly one smithingsuite_ option: smithingsuite_auto, shown, directly after town_smithy", "no current menu");
                return;
            }

            int smithyIndex = -1;
            var parts = new List<string>();
            int ownCount = 0;
            bool overviewOk = false;
            for (int i = 0; i < menu.MenuItemAmount; i++)
            {
                string id = menu.GetMenuOptionIdString(i);
                if (id == "town_smithy")
                {
                    smithyIndex = i;
                }
            }

            for (int i = 0; i < menu.MenuItemAmount; i++)
            {
                string id = menu.GetMenuOptionIdString(i);
                if (id != null && id.StartsWith("smithingsuite_", StringComparison.Ordinal))
                {
                    bool shown = menu.GetMenuOptionConditionsHold(Game.Current, context, i);
                    bool enabled = menu.GetGameMenuOption(i).IsEnabled;
                    string where = smithyIndex < 0 ? "no town_smithy" : i < smithyIndex ? "before town_smithy" : "after town_smithy";
                    ownCount++;
                    overviewOk = id == AutoOptionId && shown && smithyIndex >= 0 && i == smithyIndex + 1;
                    parts.Add(id + " [index " + i + ", shown " + shown + ", enabled " + enabled + ", " + where + "]");
                }
            }

            bool retiredAbsent = true;
            for (int i = 0; i < menu.MenuItemAmount; i++)
            {
                string id = menu.GetMenuOptionIdString(i);
                if (id == "smithingsuite_overview" || id == "smithingsuite_town")
                {
                    retiredAbsent = false;
                }
            }

            ctx.Check("menu.retired-options-absent", retiredAbsent, "smithingsuite_overview and smithingsuite_town are absent", retiredAbsent ? "ok" : "present");
            ctx.Check("menu.smithing-options", ownCount == 1 && overviewOk, "exactly one smithingsuite_ option: smithingsuite_auto, shown, directly after town_smithy",
                (parts.Count == 0 ? "none" : string.Join("; ", parts)) + " (town_smithy index " + smithyIndex + ", menu " + menu.StringId + ", " + menu.MenuItemAmount + " options)");
        }

        /// <summary>What O3 says must be unchanged by a window that is opened from a town menu option and closed again.</summary>
        internal sealed class OpenState
        {
            public string MenuId;
            public CampaignTimeControlMode TimeMode;
            public double Seconds;
            public ScreenBase TopScreen;
            public ScreenLayer FocusedLayer;

            public static OpenState Capture()
            {
                MenuContext context = Campaign.Current.CurrentMenuContext;
                return new OpenState
                {
                    MenuId = context == null || context.GameMenu == null ? null : context.GameMenu.StringId,
                    TimeMode = Campaign.Current.TimeControlMode,
                    Seconds = CampaignTime.Now.ToSeconds,
                    TopScreen = ScreenManager.TopScreen,
                    FocusedLayer = ScreenManager.FocusedLayer
                };
            }
        }

        // O3: after the window is gone the game is as the town menu left it.
        private static void CheckAfterClose(IScenarioContext ctx, string prefix, OpenState before)
        {
            OpenState after = OpenState.Capture();
            ctx.Check(prefix + ".o3-menu", before.MenuId == "town" && after.MenuId == before.MenuId, "menu is still 'town'",
                "before " + before.MenuId + ", after " + after.MenuId);
            ctx.Check(prefix + ".o3-time-mode", after.TimeMode == before.TimeMode, "TimeControlMode unchanged",
                "before " + before.TimeMode + ", after " + after.TimeMode);
            double elapsed = after.Seconds - before.Seconds;
            if (before.TimeMode == CampaignTimeControlMode.Stop)
            {
                // Time is stopped in the town menu, so no campaign time may pass while the window was open.
                ctx.Check(prefix + ".o3-date", elapsed == 0, "campaign time did not advance while the window was open", elapsed + " s");
            }
            else
            {
                ctx.Log(prefix + ".o3-date not checked: time mode was " + before.TimeMode + ", elapsed " + elapsed + " s");
            }

            bool sameScreen = before.TopScreen != null && ReferenceEquals(ScreenManager.TopScreen, before.TopScreen);
            ctx.Check(prefix + ".o3-top-screen", sameScreen, "the screen that was on top before opening is on top again",
                "before " + (before.TopScreen?.GetType().Name ?? "null") + ", after " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
            ScreenLayer focus = ScreenManager.FocusedLayer;
            bool focusOk = focus != null && ScreenManager.TopScreen != null && ScreenManager.TopScreen.Layers.Contains(focus);
            ctx.Check(prefix + ".o3-focus", focusOk, "FocusedLayer is a layer of the top screen",
                focus == null ? "null (before: " + (before.FocusedLayer == null ? "null" : before.FocusedLayer.GetType().Name) + ")" : focus.GetType().Name);
            CheckCraftingAfterClose(ctx, prefix);
        }

        internal sealed class ScreenRef
        {
            public SmithyOverviewScreen Screen;
            public OpenState State;
        }

        private static IEnumerable<ScenarioStep> WaitForScreen(ScreenRef result)
        {
            result.Screen = null;
            for (int tick = 0; tick < ScreenWaitTicks; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                SmithyOverviewScreen screen = ScreenManager.TopScreen as SmithyOverviewScreen;
                if (screen != null && DataSource(screen) != null && FindLayer(screen) != null)
                {
                    result.Screen = screen;
                    yield break;
                }
            }
        }

        private static bool MentionsStamina(string text)
        {
            return text.IndexOf("stamina", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Slice 9: the renamed buttons (the rig runs in English).
        private static void CheckTexts(IScenarioContext ctx, SmithyOverviewVM vm)
        {
            ctx.Check("texts.buttons", vm.ReplanText == "Refresh" && vm.ExecuteText == "Smelt and refine now",
                "buttons read 'Refresh' and 'Smelt and refine now'", vm.ReplanText + " / " + vm.ExecuteText);
        }

        // The window keeps the plan it shows in a private field; Execute replays exactly that.
        private static RunPreview PreviewOf(SmithyOverviewVM vm)
        {
            FieldInfo field = typeof(SmithyOverviewVM).GetField("_preview", BindingFlags.Instance | BindingFlags.NonPublic);
            return field == null ? null : field.GetValue(vm) as RunPreview;
        }

        // A second ordinary weapon stack, so that leaving one out must not stop the other from smelting.
        private const string SecondWeaponItemId = "peasant_hammer_1_t1";
        private const int SecondWeaponCount = 6;

        // Unticks the maul stack: it leaves the plan (both smelt phases) while the hammer stack still smelts, the "Left out"
        // section sits between Smelting and Refining, the fingerprint still matches the live state, and the window's confirmed
        // run (what "Yes" calls) does what the shown plan says and re-plans with the exclusion still applied.
        private static IEnumerable<ScenarioStep> LeftOutPart(IScenarioContext ctx, OverviewFixture fixture)
        {
            ItemObject second = MBObjectManager.Instance.GetObject<ItemObject>(SecondWeaponItemId);
            bool secondOk = second != null && second.WeaponDesign != null
                && !SmeltScenarioSupport.GetLockedKeys().Contains(SmeltScenarioSupport.LockKey(second, null));
            ctx.Check("leftout.second-weapon", secondOk, SecondWeaponItemId + " exists with a WeaponDesign and is not locked", secondOk ? "ok" : "unusable");
            if (!secondOk)
            {
                yield break;
            }

            fixture.Roster.AddToCounts(second, SecondWeaponCount);
            fixture.Roster.AddToCounts(DefaultItems.HardWood, 2 * SecondWeaponCount);
            yield return ScenarioStep.Ticks(1);

            var holder = new ScreenRef();
            foreach (ScenarioStep step in OpenOverviewByClick(ctx, "leftout.window", holder))
            {
                yield return step;
            }

            OpenState open = holder.State;

            bool up = holder.Screen != null;
            ctx.Check("leftout.window.top", up, "SmithyOverviewScreen on top", up ? "ok" : "not up");
            if (!up)
            {
                yield break;
            }

            SmithyOverviewVM vm = DataSource(holder.Screen);
            yield return ScenarioStep.Ticks(2);
            RunPreview first = PreviewOf(vm);
            string key = first == null ? null : first.Before.Candidates.Where(c => c.ItemId == fixture.Weapon.StringId).Select(c => c.StackKey).FirstOrDefault();
            string otherKey = first == null ? null : first.Before.Candidates.Where(c => c.ItemId == second.StringId).Select(c => c.StackKey).FirstOrDefault();
            ActionRowVM row = key == null ? null : vm.Actions.FirstOrDefault(r => r.HasToggle && r.IsIncluded && r.StackKey == key);
            ctx.Check("leftout.toggle-present", row != null && otherKey != null, "a ticked smelt row for each of the two stacks exists",
                "maul " + (row == null ? "none" : row.ActionText) + ", hammer key " + (otherKey ?? "none"));
            if (row == null || otherKey == null)
            {
                foreach (ScenarioStep step in CloseByClick(ctx, "leftout.abort", holder.Screen, false))
                {
                    yield return step;
                }

                yield break;
            }

            int maulBefore = fixture.Roster.GetItemNumber(fixture.Weapon);
            int hammerBefore = fixture.Roster.GetItemNumber(second);
            foreach (ScenarioStep step in ClickRowToggle(ctx, "leftout.click-toggle", holder.Screen, vm, row))
            {
                yield return step;
            }

            yield return ScenarioStep.Ticks(2);

            // The plan's own smelt actions, not the VM's input set.
            RunPreview preview = PreviewOf(vm);
            ctx.Check("leftout.preview", preview != null && !ReferenceEquals(preview, first), "the toggle re-planned (a new preview)", preview == null ? "null" : "ok");
            if (preview == null)
            {
                foreach (ScenarioStep step in CloseByClick(ctx, "leftout.abort2", holder.Screen, false))
                {
                    yield return step;
                }

                yield break;
            }

            IEnumerable<SmeltAction> smelts = preview.Smelt.Actions.Concat(preview.Rest.Actions).ToList();
            int maulSmelts = smelts.Count(a => a.StackKey == key);
            int hammerSmelts = smelts.Count(a => a.StackKey == otherKey);
            ctx.Check("leftout.not-planned", maulSmelts == 0, "no planned smelt (SMELT or REST SMELT) targets the left-out maul stack", maulSmelts + " smelts");
            ctx.Check("leftout.other-planned", hammerSmelts > 0, "the other weapon stack still has planned smelts", hammerSmelts + " smelts");

            bool header = vm.Actions.Any(r => r.IsHeader && r.ActionText.StartsWith("Left out", StringComparison.Ordinal));
            bool leftOutRow = vm.Actions.Any(r => r.HasToggle && !r.IsIncluded && r.StackKey == key);
            bool ticked = vm.Actions.Any(r => r.HasToggle && r.IsIncluded && r.StackKey == key);
            ctx.Check("leftout.section", header && leftOutRow && !ticked, "'Left out' header and an unticked row for the stack, no ticked row left",
                "header " + header + ", unticked row " + leftOutRow + ", ticked row " + ticked);
            int headerIndex = vm.Actions.ToList().FindIndex(r => r.IsHeader && r.ActionText.StartsWith("Left out", StringComparison.Ordinal));
            int refineIndex = vm.Actions.ToList().FindIndex(r => r.IsHeader && r.ActionText.EndsWith(". Refining", StringComparison.Ordinal));
            ctx.Check("leftout.position", headerIndex >= 0 && (refineIndex < 0 || headerIndex < refineIndex),
                "'Left out' comes before the Refining phase", "left out at " + headerIndex + ", refining at " + refineIndex);
            ctx.Check("leftout.reasons-block", vm.Reasons.All(r => !string.IsNullOrEmpty(r.Text)), "reason lines are well-formed", vm.Reasons.Count + " lines");

            var connector = new RecordingConnector(fixture.Roster, fixture.SmithingModel);
            RunPreview unfiltered = OverviewStaleScenario.Preview(connector);
            ctx.Check("leftout.fingerprint", unfiltered.Fingerprint == preview.Fingerprint, "exclusions leave the fingerprint equal to the live state's",
                preview.Fingerprint == unfiltered.Fingerprint ? "equal" : "differs");

            foreach (ScenarioStep step in ctx.Screenshot("overview-left-out"))
            {
                yield return step;
            }

            // The run: ExecuteButton click, the confirmation inquiry shown, then its Yes delegate (see RunByClick).
            ctx.Check("leftout.can-execute", vm.CanExecute, "Execute is enabled for the plan without the stack", "CanExecute " + vm.CanExecute);
            if (vm.CanExecute)
            {
                foreach (ScenarioStep step in RunByClick(ctx, "leftout.run", holder.Screen))
                {
                    yield return step;
                }

                int maulAfter = fixture.Roster.GetItemNumber(fixture.Weapon);
                int hammerAfter = fixture.Roster.GetItemNumber(second);
                ctx.Check("leftout.count-unchanged", maulAfter == maulBefore, "the left-out stack's count is unchanged", maulBefore + " -> " + maulAfter);
                ctx.Check("leftout.other-smelted", hammerBefore - hammerAfter == hammerSmelts, "the other stack lost exactly the previewed smelts",
                    hammerBefore + " -> " + hammerAfter + ", previewed " + hammerSmelts);
                List<string> diffs = OverviewStaleScenario.StockDiffs(preview);
                ctx.Check("leftout.stock-after", diffs.Count == 0, "live 9-material stock == preview.After.Stock", diffs.Count == 0 ? "equal" : string.Join("; ", diffs));

                RunPreview replanned = PreviewOf(vm);
                bool kept = replanned != null && !ReferenceEquals(replanned, preview) && replanned.ExcludedStacks.Contains(key)
                    && vm.Actions.Any(r => r.HasToggle && !r.IsIncluded && r.StackKey == key);
                ctx.Check("leftout.replanned", kept, "the window re-planned with the exclusion still applied and the stack still listed under Left out",
                    replanned == null ? "no preview" : "new preview " + !ReferenceEquals(replanned, preview) + ", excluded " + replanned.ExcludedStacks.Contains(key));
            }

            foreach (ScenarioStep step in CloseByClick(ctx, "leftout.close", holder.Screen, false))
            {
                yield return step;
            }

            yield return ScenarioStep.Ticks(2);
            CheckAfterClose(ctx, "leftout.close", open);
        }

        // The owner's case: one smith at full stamina, Hardwood 1, every other material 0, no weapons. The reasons must name
        // the missing weapons and the closest refine recipe with the live formula's counts, and never stamina.
        private static IEnumerable<ScenarioStep> HardwoodPart(IScenarioContext ctx, OverviewFixture fixture)
        {
            // The roster was emptied by the empty part; the fixture's Restore removes this wood again.
            fixture.RefillStamina();
            fixture.Roster.AddToCounts(DefaultItems.HardWood, 1);
            yield return ScenarioStep.Ticks(1);

            var connector = new RecordingConnector(fixture.Roster, fixture.SmithingModel);
            RunPreview preview = OverviewStaleScenario.Preview(connector);
            IReadOnlyList<PlanGapReason> reasons = PlanGapAnalyzer.Analyze(preview, null, null);
            PlanGapReason noWeapon = reasons.FirstOrDefault(r => r.Kind == PlanGapKind.NoSmeltableWeapon);
            PlanGapReason refine = reasons.FirstOrDefault(r => r.Kind == PlanGapKind.NoRefineMaterials);
            ctx.Check("hardwood.setup", preview.IsEmpty && preview.Before.Stock.Get(7) == 1, "empty plan with Hardwood exactly 1",
                "empty " + preview.IsEmpty + ", wood " + preview.Before.Stock.Get(7));
            ctx.Check("hardwood.no-weapon-reason", noWeapon != null, "analyzer reports 'no weapon to smelt'", string.Join(",", reasons.Select(r => r.Kind.ToString())));
            ctx.Check("hardwood.refine-reason", refine != null, "analyzer reports the refine materials gap", string.Join(",", reasons.Select(r => r.Kind.ToString())));
            ctx.Check("hardwood.no-stamina-reason", !reasons.Any(r => r.Kind == PlanGapKind.NoStaminaForRefine || r.Kind == PlanGapKind.SmeltBudgetTooSmall),
                "no stamina reason kind", string.Join(",", reasons.Select(r => r.Kind.ToString())));

            // The counts of the named recipe come from the live smith's formulas, not from the analyzer.
            SmithSnapshot smith = preview.Before.Smiths.FirstOrDefault();
            RefineFormulaSnapshot live = refine == null || smith == null ? null : smith.RefineFormulas.FirstOrDefault(f => f.FormulaIndex == refine.Recipe.FormulaIndex);
            string expectedInputs = null;
            if (live != null)
            {
                expectedInputs = live.Input1Count + " " + MaterialName(fixture, live.Input1);
                if (live.HasSecondInput)
                {
                    expectedInputs += " + " + live.Input2Count + " " + MaterialName(fixture, live.Input2);
                }
            }

            var holder = new ScreenRef();
            foreach (ScenarioStep step in OpenOverviewByClick(ctx, "hardwood.window", holder))
            {
                yield return step;
            }

            OpenState open = holder.State;

            bool up = holder.Screen != null;
            ctx.Check("hardwood.window.top", up, "SmithyOverviewScreen on top", up ? "ok" : "not up");
            if (!up)
            {
                yield break;
            }

            SmithyOverviewVM vm = DataSource(holder.Screen);
            yield return ScenarioStep.Ticks(2);
            List<string> lines = vm.Reasons.Select(r => r.Text).ToList();
            ctx.Check("hardwood.status", vm.StatusText == "Nothing to do right now." && !vm.CanExecute, "status 'Nothing to do right now.', Execute disabled", vm.StatusText + ", CanExecute " + vm.CanExecute);
            ctx.Check("hardwood.window-no-weapon", lines.Any(l => l.StartsWith("Nothing to smelt: no weapon", StringComparison.Ordinal)), "a reason line says no weapon can be smelted", string.Join(" | ", lines));
            ctx.Check("hardwood.window-refine-counts", expectedInputs != null && lines.Any(l => l.StartsWith("Nothing to refine:", StringComparison.Ordinal) && l.Contains(expectedInputs)),
                "a refine reason line names the recipe with the live formula's inputs '" + expectedInputs + "'", string.Join(" | ", lines));
            ctx.Check("hardwood.window-no-stamina", !lines.Any(MentionsStamina), "no reason line mentions stamina", string.Join(" | ", lines));
            foreach (ScenarioStep step in ctx.Screenshot("overview-empty-hardwood"))
            {
                yield return step;
            }

            foreach (ScenarioStep step in CloseByClick(ctx, "hardwood.close", holder.Screen, false))
            {
                yield return step;
            }

            yield return ScenarioStep.Ticks(2);
            CheckAfterClose(ctx, "hardwood.close", open);

            // Second state: Hardwood 2, no ore, no weapons. The charcoal recipe is applicable but makes no iron, so the
            // refine phase is empty and must still say why (never only the fallback line).
            fixture.Roster.AddToCounts(DefaultItems.HardWood, 1);
            yield return ScenarioStep.Ticks(1);
            RunPreview preview2 = OverviewStaleScenario.Preview(new RecordingConnector(fixture.Roster, fixture.SmithingModel));
            IReadOnlyList<PlanGapReason> reasons2 = PlanGapAnalyzer.Analyze(preview2, null, null);
            ctx.Check("hardwood2.setup", preview2.IsEmpty && preview2.Before.Stock.Get(7) == 2, "empty plan with Hardwood exactly 2",
                "empty " + preview2.IsEmpty + ", wood " + preview2.Before.Stock.Get(7));
            ctx.Check("hardwood2.refine-reason", reasons2.Any(r => r.Kind == PlanGapKind.NoRefineMaterials) && !reasons2.Any(r => r.Kind == PlanGapKind.NoReasonFound),
                "refine reason kind is NoRefineMaterials and no reason is the fallback", string.Join(",", reasons2.Select(r => r.Kind.ToString())));

            var holder2 = new ScreenRef();
            foreach (ScenarioStep step in OpenOverviewByClick(ctx, "hardwood2.window", holder2))
            {
                yield return step;
            }

            OpenState open2 = holder2.State;

            bool up2 = holder2.Screen != null;
            ctx.Check("hardwood2.window.top", up2, "SmithyOverviewScreen on top", up2 ? "ok" : "not up");
            if (!up2)
            {
                yield break;
            }

            SmithyOverviewVM vm2 = DataSource(holder2.Screen);
            yield return ScenarioStep.Ticks(2);
            List<string> lines2 = vm2.Reasons.Select(r => r.Text).ToList();
            ctx.Check("hardwood2.window-refine", lines2.Any(l => l.StartsWith("Nothing to refine:", StringComparison.Ordinal)) && !lines2.Any(l => l.StartsWith("No single reason found", StringComparison.Ordinal)),
                "a refine reason line is shown and no 'No single reason found' line", string.Join(" | ", lines2));
            // The Esc path: the key is not injected, so this calls the screen's Close() exactly as the Exit-hotkey branch of
            // its OnFrameTick does (the other openings close through the VM's close command, the Close button).
            CloseLikeEsc(holder2.Screen);
            yield return ScenarioStep.Ticks(2);
            CheckAfterClose(ctx, "hardwood2.close.esc-path", open2);
        }

        private static bool IsInside(Widget widget, Widget ancestor)
        {
            for (Widget w = widget; w != null; w = w.ParentWidget)
            {
                if (ReferenceEquals(w, ancestor))
                {
                    return true;
                }
            }

            return false;
        }

        private static int CountVisible(Widget widget, string id)
        {
            int count = widget.Id == id && widget.IsVisible ? 1 : 0;
            for (int i = 0; i < widget.ChildCount; i++)
            {
                count += CountVisible(widget.GetChild(i), id);
            }

            return count;
        }

        // AC-L2: "Protected stacks" is its own panel, collapsed by default (list hidden, count visible), the Show/Hide button sits in its header.
        private static void CheckBlockedPanel(IScenarioContext ctx, Widget root, SmithyOverviewVM vm)
        {
            Widget panel = root.FindChild("BlockedPanel", true);
            Widget header = root.FindChild("BlockedHeader", true);
            Widget field = root.FindChild("BlockedField", true);
            Widget title = root.FindChild("BlockedTitle", true);
            Widget toggle = root.FindChild("BlockedToggle", true);
            bool found = panel != null && header != null && field != null && title != null && toggle != null;
            ctx.Check("blocked.parts", found, "BlockedPanel, BlockedHeader, BlockedField, BlockedTitle and BlockedToggle exist", found ? "ok" : "missing");
            if (!found)
            {
                return;
            }

            ctx.Check("blocked.collapsed-default", !vm.BlockedExpanded && !field.IsVisible && vm.BlockedToggleText == "Show",
                "BlockedExpanded false, the list container not visible, the button reads 'Show'",
                "expanded " + vm.BlockedExpanded + ", field visible " + field.IsVisible + ", button '" + vm.BlockedToggleText + "'");
            bool count = title.IsVisible && System.Text.RegularExpressions.Regex.IsMatch(vm.BlockedHeaderText, @"\(\d+\)");
            ctx.Check("blocked.count-visible", count, "the header title is visible and carries the count '(N)'", "visible " + title.IsVisible + ", text '" + vm.BlockedHeaderText + "'");
            ctx.Check("blocked.toggle-in-header", IsInside(toggle, header) && IsInside(header, panel) && toggle.IsVisible && !IsInside(toggle, field),
                "BlockedToggle is a visible descendant of BlockedHeader inside BlockedPanel, not of the list", "toggle visible " + toggle.IsVisible);
        }

        // The toggle shows the list and flips its label; it is collapsed again afterwards.
        private static IEnumerable<ScenarioStep> BlockedToggleCheck(IScenarioContext ctx, Widget root, SmithyOverviewVM vm, SmithyOverviewScreen screen)
        {
            Widget field = root.FindChild("BlockedField", true);
            if (field == null)
            {
                yield break;
            }

            foreach (ScenarioStep step in PressOverview(ctx, "blocked.click-show", screen, "BlockedToggle", true))
            {
                yield return step;
            }

            yield return ScenarioStep.Ticks(2);
            ctx.Check("blocked.expands", vm.BlockedExpanded && field.IsVisible && vm.BlockedToggleText == "Hide", "after the toggle the list is visible and the button reads 'Hide'",
                "expanded " + vm.BlockedExpanded + ", field visible " + field.IsVisible + ", button '" + vm.BlockedToggleText + "'");
            CheckLayout(ctx, "blocked.layout", root);
            foreach (ScenarioStep step in PressOverview(ctx, "blocked.click-hide", screen, "BlockedToggle", true))
            {
                yield return step;
            }

            yield return ScenarioStep.Ticks(2);
            ctx.Check("blocked.collapses", !vm.BlockedExpanded && !field.IsVisible, "toggled again the list is hidden", "expanded " + vm.BlockedExpanded + ", field visible " + field.IsVisible);
        }

        // AC-L3: when the plan makes charcoal for its own smelts, that refine sits inside the Smelting group, flagged, indented and labelled.
        private static void CheckPreparationRow(IScenarioContext ctx, Widget root, SmithyOverviewVM vm)
        {
            RunPreview preview = PreviewOf(vm);
            int planned = preview == null ? 0 : preview.Smelt.CharcoalActions.Count + preview.Rest.CharcoalActions.Count;
            List<ActionRowVM> rows = vm.Actions.ToList();
            int prep = rows.FindIndex(r => r.IsPreparation);
            if (planned == 0)
            {
                ctx.Log("preparation row not exercised: the plan makes no charcoal for its smelts");
                return;
            }

            int smeltHeader = rows.FindIndex(r => r.IsHeader && r.ActionText.StartsWith("1.", StringComparison.Ordinal));
            int refineHeader = rows.FindIndex(r => r.IsHeader && r.ActionText.EndsWith(". Refining", StringComparison.Ordinal));
            bool inGroup = prep >= 0 && smeltHeader >= 0 && prep > smeltHeader && (refineHeader < 0 || prep < refineHeader);
            ctx.Check("prep.flagged", inGroup && rows[prep].ReasonText == "Prepares charcoal for smelting",
                "a flagged charcoal row inside the Smelting group, labelled 'Prepares charcoal for smelting'",
                "planned charcoal refines " + planned + ", row " + prep + ", smelting header " + smeltHeader + ", refining header " + refineHeader
                + (prep >= 0 ? ", reason '" + rows[prep].ReasonText + "'" : ""));
            int indents = CountVisible(root, "PreparationIndent");
            ctx.Check("prep.indented", indents == rows.Count(r => r.IsPreparation) && indents > 0, "one visible indent widget per flagged row", indents + " visible, " + rows.Count(r => r.IsPreparation) + " flagged");
        }

        // The overview's button ids (prefab widget ids): each real click must have left a UI line with button=<id>.
        private static readonly string[] ProofButtonIds =
        {
            CraftingEntry.ButtonId, "ExecuteButton", "CloseButton", "CornerCloseButton", "ReplanButton", "BlockedToggle", "StackToggle", "SmithRow"
        };

        // Proof log (SPEC-SLICE11 AC2/AC3), read from the log this process wrote since the scenario started.
        private static void CheckProofLog(IScenarioContext ctx, ModLogTail tail, List<string> clicks)
        {
            List<ProofLine> all = tail.ProofLines();
            string summary;
            string diff = ModLogTail.ClickDiff(all, "UI", clicks, ProofButtonIds, out summary);
            ctx.Check("proof.ui-lines", diff == null && summary != "no click of the known buttons",
                "every real click of our buttons has a UI line with button=<widget id> (at least as many lines as clicks)", diff ?? summary);

            List<ProofLine> windowRuns = all.Where(l => l.Tag == "RUN" && l.Has("source", "window")).ToList();
            int yes = all.Count(l => l.Tag == "UI" && l.Has("button", "ExecuteButton") && l.Has("result", "confirmation answered yes"));
            int runEnds = all.Count(l => l.Tag == "RUN-END");
            int shown = all.Count(l => l.Tag == "UI" && l.Has("button", "ExecuteButton") && l.Has("result", "confirm shown"));
            ctx.Check("proof.window-run", windowRuns.Count >= 1 && windowRuns.Count == yes && runEnds == windowRuns.Count && shown >= yes,
                "each confirmed run in the window wrote RUN source=window and a RUN-END (and the click 'confirm shown' before it)",
                windowRuns.Count + " RUN source=window, " + yes + " 'answered yes', " + runEnds + " RUN-END, " + shown + " 'confirm shown'");

            int opened = all.Count(l => l.Tag == "UI" && l.Has("window", "overview") && l.Has("result", "opened") && l.Has("from", "crafting-button"));
            int esc = all.Count(l => l.Tag == "UI" && l.Has("window", "overview") && l.Has("result", "closed") && l.Has("via", "esc"));
            ctx.Check("proof.window-open-esc", opened >= 1 && esc >= 1, "the window logged 'opened from=crafting-button' and the Esc-path close 'via=esc'",
                opened + " opened lines, " + esc + " esc closes");

            // The slider parts move the share and put it back before every close, so the share is unchanged at each close:
            // the window must NOT write a SLIDER line (a line would claim a change that did not happen). The positive case
            // (old->new, saved) is not exercised here because the close would persist a test value to the player's MCM file.
            List<ProofLine> sliders = all.Where(l => l.Tag == "SLIDER").ToList();
            ctx.Check("proof.slider-none-when-unchanged", sliders.Count == 0, "no SLIDER line: the slider was restored before every close",
                sliders.Count == 0 ? "none" : string.Join(" | ", sliders.Select(l => l.Raw)));
        }

        // The signature of what the window shows for the selected smith: stamina now -> after, counts, number of rows.
        private static string PlanSignature(SmithyOverviewVM vm)
        {
            SmithRowVM row = vm.Smiths.FirstOrDefault(r => r.IsSelected);
            return (row == null ? "no smith" : row.StaminaText + " | " + row.CountsText) + " | " + vm.Actions.Count + " rows | " + vm.PlanStaminaText;
        }

        // AC-S1: the slider stays a VM setter (SetSmeltShare, what a drag sets): a drag cannot be simulated. Setting the bound property changes the plan and the MCM instance's value (the slider-* shots of SliderPositionsPart show it); then it is put back.
        private static IEnumerable<ScenarioStep> SliderPart(IScenarioContext ctx, Widget root, SmithyOverviewVM vm)
        {
            SmithingSuiteMcmSettings mcm = SmithingSuiteMcmSettings.Instance;
            SliderWidget slider = root.FindChild("SmeltShareSlider", true) as SliderWidget;
            ctx.Check("slider.exists", slider != null && mcm != null, "SmeltShareSlider is a SliderWidget and the MCM instance exists", slider == null ? "no slider" : mcm == null ? "no MCM" : "ok");
            if (slider == null || mcm == null)
            {
                yield break;
            }

            int original = vm.SmeltSharePercent;
            try
            {
                string before = PlanSignature(vm);
                int target = original >= 50 ? 0 : 100;
                ctx.Check("slider.initial", original == SmithingSuiteConfig.SmeltStaminaSharePercent && original == mcm.SmeltStaminaSharePercent && slider.ValueInt == original,
                    "the slider starts at the effective setting", "vm " + original + ", config " + SmithingSuiteConfig.SmeltStaminaSharePercent + ", mcm " + mcm.SmeltStaminaSharePercent + ", widget " + slider.ValueInt);

                vm.SetSmeltShare(target);
                yield return ScenarioStep.Ticks(2);
                string after = PlanSignature(vm);
                ctx.Check("slider.plan-changed", after != before, "(VM setter, no drag) the plan shown for the selected smith differs after the slider moved " + original + " -> " + target,
                    "before [" + before + "], after [" + after + "]");
                ctx.Check("slider.config", SmithingSuiteConfig.SmeltStaminaSharePercent == target, "SmithingSuiteConfig.SmeltStaminaSharePercent == " + target, SmithingSuiteConfig.SmeltStaminaSharePercent.ToString());
                ctx.Check("slider.mcm", mcm.SmeltStaminaSharePercent == target, "the MCM instance's Smelt Stamina Share == " + target, mcm.SmeltStaminaSharePercent.ToString());
                ctx.Check("slider.widget-follows", slider.ValueInt == target && vm.SmeltShareText.Contains(target + "%"), "the widget value and the label follow the VM",
                    "widget " + slider.ValueInt + ", label '" + vm.SmeltShareText + "'");

                vm.SetSmeltShare(original);
                yield return ScenarioStep.Ticks(2);
                ctx.Check("slider.restored", PlanSignature(vm) == before && SmithingSuiteConfig.SmeltStaminaSharePercent == original && mcm.SmeltStaminaSharePercent == original,
                    "the original value and plan are back", "plan [" + PlanSignature(vm) + "], config " + SmithingSuiteConfig.SmeltStaminaSharePercent + ", mcm " + mcm.SmeltStaminaSharePercent);
            }
            finally
            {
                // The slider writes the live MCM instance: always put the starting value back, whatever failed above.
                vm.SetSmeltShare(original);
            }
        }

        // The player's finding (job 20261215-161907-f58e): the handle sat about 5% left of the track at the low end, because the
        // SliderWidget was wider (400) than the centred track art (362). SliderWidget places the handle at (width - handle) x
        // ratio and the fill at width x ratio, both from its own left edge, so it must sit inside the track like vanilla's
        // 338. At 0, 50 and 100 % this checks that the slider is centred on the track, the handle stays inside the track and
        // the fill ends at the handle; one screenshot per value. The OverviewSlider rectangle is logged in the detail so the
        // screenshots can be cropped to the slider. The starting value is always put back.
        private static IEnumerable<ScenarioStep> SliderPositionsPart(IScenarioContext ctx, string prefix, string shotSuffix, Widget root, SmithyOverviewVM vm)
        {
            SliderWidget slider = root.FindChild("SmeltShareSlider", true) as SliderWidget;
            Widget track = root.FindChild("SliderTrack", true);
            Widget filler = root.FindChild("Filler", true);
            Widget handle = root.FindChild("SliderHandle", true);
            Widget area = root.FindChild("OverviewSlider", true);
            bool found = slider != null && track != null && filler != null && handle != null && area != null;
            ctx.Check(prefix + ".parts", found, "SmeltShareSlider, SliderTrack, Filler, SliderHandle and OverviewSlider exist", found ? "ok" : "missing");
            if (!found)
            {
                yield break;
            }

            int original = vm.SmeltSharePercent;
            float? firstLeft = null;
            float maxShift = 0f;
            try
            {
                foreach (KeyValuePair<string, int> position in new[] { new KeyValuePair<string, int>("min", 0), new KeyValuePair<string, int>("mid", 50), new KeyValuePair<string, int>("max", 100) })
                {
                    vm.SetSmeltShare(position.Value);
                    yield return ScenarioStep.Ticks(3);
                    float ratio = position.Value / 100f;
                    float sliderLeft = slider.GlobalPosition.X;
                    firstLeft = firstLeft ?? sliderLeft;
                    maxShift = Math.Max(maxShift, Math.Abs(sliderLeft - firstLeft.Value));
                    float width = slider.Size.X;
                    float trackLeft = track.GlobalPosition.X;
                    float trackRight = trackLeft + track.Size.X;
                    float handleLeft = handle.GlobalPosition.X;
                    float handleRight = handleLeft + handle.Size.X;
                    float fillLeft = filler.GlobalPosition.X;
                    float fillRight = fillLeft + filler.Size.X;
                    const float Tolerance = 1.5f;
                    bool centred = Math.Abs(sliderLeft + width / 2f - (trackLeft + track.Size.X / 2f)) <= Tolerance;
                    bool handleInside = handleLeft >= trackLeft - Tolerance && handleRight <= trackRight + Tolerance;
                    bool handleAtValue = Math.Abs(handleLeft - (sliderLeft + (width - handle.Size.X) * ratio)) <= Tolerance;
                    bool fillMeetsHandle = Math.Abs(fillLeft - sliderLeft) <= Tolerance && fillRight >= handleLeft - Tolerance && fillRight <= handleRight + Tolerance;
                    ctx.Check(prefix + ".geometry-" + position.Key, slider.ValueInt == position.Value && centred && handleInside && handleAtValue && fillMeetsHandle,
                        "at " + position.Value + "%: slider centred on the track, handle inside the track at the value, fill from the slider's left edge to the handle",
                        "value " + slider.ValueInt + ", track " + (int)trackLeft + ".." + (int)trackRight + ", slider " + (int)sliderLeft + ".." + (int)(sliderLeft + width)
                        + ", handle " + (int)handleLeft + ".." + (int)handleRight + ", fill " + (int)fillLeft + ".." + (int)fillRight
                        + ", centred " + centred + ", inside " + handleInside + ", at-value " + handleAtValue + ", fill-meets " + fillMeetsHandle
                        + "; crop OverviewSlider " + (int)area.GlobalPosition.X + "," + (int)area.GlobalPosition.Y + "," + (int)area.Size.X + "," + (int)area.Size.Y);
                    foreach (ScenarioStep step in ctx.Screenshot("slider-" + position.Key + shotSuffix))
                    {
                        yield return step;
                    }
                }

                // The label is fixed-width: the slider must not move sideways when the value (and so the label text) changes.
                ctx.Check(prefix + ".stays-put", maxShift <= 1.5f, "the slider keeps its x position at 0, 50 and 100 %", "max shift " + maxShift.ToString("0.0") + " px");
            }
            finally
            {
                // The slider writes the live MCM instance: always put the starting value back.
                vm.SetSmeltShare(original);
            }
        }

        private static string MaterialName(OverviewFixture fixture, int ordinal)
        {
            ItemObject item = fixture.SmithingModel.GetCraftingMaterialItem((CraftingMaterials)ordinal);
            return item == null || item.Name == null ? ordinal.ToString() : item.Name.ToString();
        }

        // The screen keeps its VM private (production code is not edited for the test).
        private static SmithyOverviewVM DataSource(SmithyOverviewScreen screen)
        {
            FieldInfo field = typeof(SmithyOverviewScreen).GetField("_dataSource", BindingFlags.Instance | BindingFlags.NonPublic);
            return field == null ? null : field.GetValue(screen) as SmithyOverviewVM;
        }

        private static GauntletLayer FindLayer(ScreenBase screen)
        {
            for (int i = 0; i < screen.Layers.Count; i++)
            {
                GauntletLayer layer = screen.Layers[i] as GauntletLayer;
                if (layer != null && layer.UIContext != null && layer.UIContext.Root != null)
                {
                    return layer;
                }
            }

            return null;
        }
    }
}
