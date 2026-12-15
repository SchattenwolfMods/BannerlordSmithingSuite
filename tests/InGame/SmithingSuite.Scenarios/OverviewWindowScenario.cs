using System;
using System.Collections.Generic;
using System.Reflection;
using SmithingSuite.UI.Overview;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.Party;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-6a (AC11, structure): puts the main party into a town and opens the Smithy overview window
    /// like a player: finds the "smithingsuite_overview" option in the live town menu, checks its
    /// condition and runs its consequence (the real connector and trace). Then walks the live Gauntlet
    /// widget tree and checks the sections, the 9 material rows, the smith list and the Execute
    /// button state and takes screenshots; closing through the VM's close command must execute nothing (roster and
    /// stamina snapshot identical). With an empty plan the Execute button must be disabled. After each
    /// close the O3 checks of SPEC-SLICE8-UI run: the town menu, the time mode, the date and the
    /// focused layer are as before opening. The party leaves the town again in the finally block.
    /// </summary>
    public sealed class OverviewWindowScenario : IScenario
    {
        private const int ScreenWaitTicks = 60;
        private const int MaterialRowCount = 9;
        private const string OverviewOptionId = "smithingsuite_overview";

        private static readonly string[] WidgetIds =
        {
            "SmithyOverviewRoot", "OverviewTitle", "OverviewHeader", "SmithSection", "SmithList", "ActionSection", "ActionList",
            "MaterialSection", "MaterialRows", "BlockedSection", "BlockedList", "StatusLine", "ReplanButton", "ExecuteButton", "CloseButton"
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

                // Part 1: a non-empty plan, opened through the town menu option.
                OpenState openState1 = OpenState.Capture();
                OpenFromTownMenu(ctx, "window");
                SmithyOverviewScreen screen = null;
                for (int tick = 0; tick < ScreenWaitTicks; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                    screen = ScreenManager.TopScreen as SmithyOverviewScreen;
                    if (screen != null && DataSource(screen) != null && FindLayer(screen) != null)
                    {
                        break;
                    }

                    screen = null;
                }

                bool up = screen != null;
                ctx.Check("window.top", up, "SmithyOverviewScreen on top with a data source and a Gauntlet layer",
                    up ? "ok" : "not up after " + ScreenWaitTicks + " ticks, top screen: " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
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

                // Rig bug (2026-12-15): the first shot of a run still shows the loading screen, so take
                // a throwaway shot first. Remove once the rig fixes it.
                foreach (ScenarioStep step in ctx.Screenshot("warmup"))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in ctx.Screenshot("overview-filled"))
                {
                    yield return step;
                }

                // Close via the VM's close command: executes nothing.
                vm.ExecuteClose();
                yield return ScenarioStep.Ticks(2);
                bool gone = !(ScreenManager.TopScreen is SmithyOverviewScreen);
                ctx.Check("close.screen-gone", gone, "no SmithyOverviewScreen on top after ExecuteClose",
                    gone ? "ok" : "still on top");
                CheckAfterClose(ctx, "close", openState1);
                string afterClose = fixture.Snapshot();
                ctx.Check("close.executes-nothing", afterClose == before, "roster and stamina identical to before opening",
                    afterClose == before ? "identical" : "before " + before + " / after " + afterClose);

                // Part 2: an empty plan (no smeltables, no materials) disables Execute.
                fixture.Stash.Clear();
                ctx.Check("empty.setup", fixture.Stash.CountLeft() == 0, "0 smithing inputs left", fixture.Stash.CountLeft().ToString());
                OpenState openState2 = OpenState.Capture();
                OpenFromTownMenu(ctx, "empty.window");
                SmithyOverviewScreen emptyScreen = null;
                for (int tick = 0; tick < ScreenWaitTicks; tick++)
                {
                    yield return ScenarioStep.Ticks(1);
                    emptyScreen = ScreenManager.TopScreen as SmithyOverviewScreen;
                    if (emptyScreen != null && DataSource(emptyScreen) != null && FindLayer(emptyScreen) != null)
                    {
                        break;
                    }

                    emptyScreen = null;
                }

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
                    foreach (ScenarioStep step in ctx.Screenshot("overview-empty"))
                    {
                        yield return step;
                    }

                    emptyVm.ExecuteClose();
                    yield return ScenarioStep.Ticks(2);
                    CheckAfterClose(ctx, "empty.close", openState2);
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
                // Pop synchronously so no layer outlives the scenario, whatever failed above.
                while (ScreenManager.TopScreen is SmithyOverviewScreen)
                {
                    ScreenManager.PopScreen();
                }

                fixture.Restore(ctx);
                TownFixture.LeaveTownNow();
            }
        }

        /// <summary>What O3 says must be unchanged by a window that is opened from a town menu option and closed again.</summary>
        private sealed class OpenState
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

        // Like a player: look the option up by id in the live menu, require its condition (Craft gate) to
        // hold and the option to be enabled, then run the consequence through the menu (RunMenuOptionConsequence
        // is what a click ends in). Throws (scenario Error) when the town menu or the option is missing:
        // there is no silent fallback to SmithyOverviewScreen.Open.
        private static void OpenFromTownMenu(IScenarioContext ctx, string prefix)
        {
            MenuContext context = Campaign.Current.CurrentMenuContext;
            GameMenu menu = context == null ? null : context.GameMenu;
            bool inTown = menu != null && menu.StringId == "town";
            ctx.Check(prefix + ".town-menu", inTown, "current menu is 'town'", menu == null ? "no menu" : menu.StringId);
            if (!inTown)
            {
                throw new InvalidOperationException("OpenFromTownMenu: the current menu is not 'town'");
            }

            int index = -1;
            for (int i = 0; i < menu.MenuItemAmount; i++)
            {
                if (menu.GetMenuOptionIdString(i) == OverviewOptionId)
                {
                    index = i;
                    break;
                }
            }

            ctx.Check(prefix + ".option-present", index >= 0, "town menu has option '" + OverviewOptionId + "'", index >= 0 ? "index " + index : "missing");
            if (index < 0)
            {
                throw new InvalidOperationException("OpenFromTownMenu: option '" + OverviewOptionId + "' is not in the town menu");
            }

            bool holds = menu.GetMenuOptionConditionsHold(Game.Current, context, index);
            bool enabled = menu.GetGameMenuOption(index).IsEnabled;
            ctx.Check(prefix + ".option-condition", holds && enabled, "option condition holds and the option is enabled",
                "condition " + holds + ", enabled " + enabled);
            if (!(holds && enabled))
            {
                throw new InvalidOperationException("OpenFromTownMenu: option '" + OverviewOptionId + "' is not available in this town");
            }

            menu.RunMenuOptionConsequence(context, index);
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
