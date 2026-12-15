using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
using TaleWorlds.ObjectSystem;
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
            "SmithyOverviewRoot", "OverviewTitle", "OverviewExplain", "OverviewHeader", "SmithSection", "SmithList", "ActionSection", "ActionList",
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

                // Rig bug (2026-12-15): the first shot of a run still shows the loading screen, so take
                // a throwaway shot first. Remove once the rig fixes it.
                foreach (ScenarioStep step in ctx.Screenshot("warmup"))
                {
                    yield return step;
                }

                // Town menu as the player sees it, then the smithing option state (T-0624, slice 9 step 0).
                yield return ScenarioStep.Ticks(5);
                foreach (ScenarioStep step in ctx.Screenshot("town-menu"))
                {
                    yield return step;
                }

                CheckSmithingOptions(ctx);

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

                CheckTexts(ctx, vm);
                ctx.Check("window.reasons-filled", vm.Reasons.All(r => !string.IsNullOrEmpty(r.Text)), "every reason line is non-empty", vm.Reasons.Count + " lines");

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

                // Part 1b: leave the weapon stack out, re-plan, execute exactly that plan.
                foreach (ScenarioStep step in LeftOutPart(ctx, fixture))
                {
                    yield return step;
                }

                // Part 2: an empty plan (no smeltables, no materials) disables Execute.
                fixture.RefillStamina();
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
                    CheckTexts(ctx, emptyVm);
                    ctx.Check("empty.status", emptyVm.StatusText == "Nothing to do right now.", "status line reads 'Nothing to do right now.'", emptyVm.StatusText);
                    ctx.Check("empty.reasons", emptyVm.Reasons.Count >= 1, ">= 1 reason line below the status line", emptyVm.Reasons.Count.ToString());
                    ctx.Check("empty.no-stamina-reason", !emptyVm.Reasons.Any(r => MentionsStamina(r.Text)), "no reason line mentions stamina (the smith has full stamina)",
                        string.Join(" | ", emptyVm.Reasons.Select(r => r.Text)));
                    foreach (ScenarioStep step in ctx.Screenshot("overview-empty"))
                    {
                        yield return step;
                    }

                    emptyVm.ExecuteClose();
                    yield return ScenarioStep.Ticks(2);
                    CheckAfterClose(ctx, "empty.close", openState2);
                }

                // Part 3: the owner's empty state - full stamina, Hardwood 1, nothing else.
                foreach (ScenarioStep step in HardwoodPart(ctx, fixture))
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
                // Pop synchronously so no layer outlives the scenario, whatever failed above.
                while (ScreenManager.TopScreen is SmithyOverviewScreen)
                {
                    ScreenManager.PopScreen();
                }

                fixture.Restore(ctx);
                TownFixture.LeaveTownNow();
            }
        }

        // The live town menu must hold exactly one smithingsuite_ option: "smithingsuite_overview", shown,
        // directly after vanilla's "town_smithy" (SPEC-SLICE9-OVERVIEW-UX D5).
        private static void CheckSmithingOptions(IScenarioContext ctx)
        {
            MenuContext context = Campaign.Current.CurrentMenuContext;
            GameMenu menu = context == null ? null : context.GameMenu;
            if (menu == null)
            {
                ctx.Check("menu.smithing-options", false, "exactly one smithingsuite_ option: smithingsuite_overview, shown, directly after town_smithy", "no current menu");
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
                    overviewOk = id == OverviewOptionId && shown && smithyIndex >= 0 && i == smithyIndex + 1;
                    parts.Add(id + " [index " + i + ", shown " + shown + ", enabled " + enabled + ", " + where + "]");
                }
            }

            ctx.Check("menu.smithing-options", ownCount == 1 && overviewOk, "exactly one smithingsuite_ option: smithingsuite_overview, shown, directly after town_smithy",
                (parts.Count == 0 ? "none" : string.Join("; ", parts)) + " (town_smithy index " + smithyIndex + ", menu " + menu.StringId + ", " + menu.MenuItemAmount + " options)");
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

        private sealed class ScreenRef
        {
            public SmithyOverviewScreen Screen;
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

        // Slice 9: the explain line, the renamed buttons (the rig runs in English).
        private static void CheckTexts(IScenarioContext ctx, SmithyOverviewVM vm)
        {
            ctx.Check("texts.explain", !string.IsNullOrWhiteSpace(vm.ExplainText), "explain line is non-empty", vm.ExplainText);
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

            OpenState open = OpenState.Capture();
            OpenFromTownMenu(ctx, "leftout.window");
            var holder = new ScreenRef();
            foreach (ScenarioStep step in WaitForScreen(holder))
            {
                yield return step;
            }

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
                vm.ExecuteClose();
                yield break;
            }

            int maulBefore = fixture.Roster.GetItemNumber(fixture.Weapon);
            int hammerBefore = fixture.Roster.GetItemNumber(second);
            row.ExecuteToggle();
            yield return ScenarioStep.Ticks(2);

            // The plan's own smelt actions, not the VM's input set.
            RunPreview preview = PreviewOf(vm);
            ctx.Check("leftout.preview", preview != null && !ReferenceEquals(preview, first), "the toggle re-planned (a new preview)", preview == null ? "null" : "ok");
            if (preview == null)
            {
                vm.ExecuteClose();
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
            int refineIndex = vm.Actions.ToList().FindIndex(r => r.IsHeader && r.ActionText.StartsWith("2.", StringComparison.Ordinal));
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

            // The confirmed path: what the confirmation's "Yes" calls (the dialog itself is not driven).
            ctx.Check("leftout.can-execute", vm.CanExecute, "Execute is enabled for the plan without the stack", "CanExecute " + vm.CanExecute);
            if (vm.CanExecute)
            {
                vm.RunConfirmed();
                yield return ScenarioStep.Ticks(2);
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

            vm.ExecuteClose();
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

            OpenState open = OpenState.Capture();
            OpenFromTownMenu(ctx, "hardwood.window");
            var holder = new ScreenRef();
            foreach (ScenarioStep step in WaitForScreen(holder))
            {
                yield return step;
            }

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

            vm.ExecuteClose();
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

            OpenState open2 = OpenState.Capture();
            OpenFromTownMenu(ctx, "hardwood2.window");
            var holder2 = new ScreenRef();
            foreach (ScenarioStep step in WaitForScreen(holder2))
            {
                yield return step;
            }

            bool up2 = holder2.Screen != null;
            ctx.Check("hardwood2.window.top", up2, "SmithyOverviewScreen on top", up2 ? "ok" : "not up");
            if (!up2)
            {
                yield break;
            }

            SmithyOverviewVM vm2 = DataSource(holder2.Screen);
            yield return ScenarioStep.Ticks(2);
            List<string> lines2 = vm2.Reasons.Select(r => r.Text).ToList();
            ctx.Check("hardwood2.window-refine", lines2.Any(l => l.StartsWith("Nothing to refine:", StringComparison.Ordinal)) && !lines2.Any(l => l.StartsWith("No reason found", StringComparison.Ordinal)),
                "a refine reason line is shown and no 'No reason found' line", string.Join(" | ", lines2));
            vm2.ExecuteClose();
            yield return ScenarioStep.Ticks(2);
            CheckAfterClose(ctx, "hardwood2.close", open2);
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
