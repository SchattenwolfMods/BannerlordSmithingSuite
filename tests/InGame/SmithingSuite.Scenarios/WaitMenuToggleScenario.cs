using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using MCM.Abstractions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.GameMenu;
using TaleWorlds.Localization;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-21: the two entries of the town wait menu. Starts with smithing off and smelting stored as on, enters the real
    /// "town_wait_menus" and reads and clicks the items of the menu's own GameMenuVM, so a missing redraw fails (no
    /// condition is called from here). Checks the localized line per state, that switching smithing on leaves smelting off,
    /// the settings and the settings file after each click (on and off), one WAIT-TOGGLE proof line per click and that the
    /// wait keeps running. Not covered: a real mouse click, the look of the entries and the tooltip popup.
    /// </summary>
    public sealed class WaitMenuToggleScenario : IScenario
    {
        private const string WaitMenuId = "town_wait_menus";
        private const string SmithingId = "smithingsuite_wait_smithing";
        private const string SmeltId = "smithingsuite_wait_smelt";

        // The expected lines, written out here on purpose: taking them from the mod would hide a wrong mapping.
        private const string SmithingOn = "{=SmithingSuite_WaitMenu_SmithingOn}Smithing while waiting: on";
        private const string SmithingOff = "{=SmithingSuite_WaitMenu_SmithingOff}Smithing while waiting: off";
        private const string SmeltOn = "{=SmithingSuite_WaitMenu_AlsoSmeltOn}Also smelt weapons: on";
        private const string SmeltOff = "{=SmithingSuite_WaitMenu_AlsoSmeltOff}Also smelt weapons: off";

        public string Id => "smithing.wait-menu-toggle";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                SmithingSuiteMcmSettings settings = fixture.Settings;
                settings.WaitSmithingEnabled = false;
                settings.WaitSmithingAlsoSmelt = true;
                BaseSettingsProvider.Instance.SaveSettings(settings);
                SmithingSuiteMcmSettings.Apply();
                CheckState(ctx, "toggle.setup-file", settings, false, true);

                Settlement town = TownFixture.FindTown(TownFixture.IsAtPeaceWithPlayer);
                if (town == null)
                {
                    throw new InvalidOperationException("no town that is not besieged, has no map event and is not at war with the player");
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                GameMenu.SwitchToMenu(WaitMenuId);
                yield return ScenarioStep.Ticks(2);
                CheckEntries(ctx, "toggle.start-entries", SmithingOff, null);

                ModLogTail log = ModLogTail.Begin();

                // Smithing on: the stored smelt switch must go off.
                Click(ctx, SmithingId);
                yield return ScenarioStep.Ticks(2);
                CheckState(ctx, "toggle.smithing-on", settings, true, false);
                CheckEntries(ctx, "toggle.smithing-on-entries", SmithingOn, SmeltOff);

                Click(ctx, SmeltId);
                yield return ScenarioStep.Ticks(2);
                CheckState(ctx, "toggle.smelt-on", settings, true, true);
                CheckEntries(ctx, "toggle.smelt-on-entries", SmithingOn, SmeltOn);
                string hint = Item(SmeltId)?.ItemHint?.HintText?.ToString();
                ctx.Check("toggle.smelt-hint", hint == Localized(SmithingSuite.Logic.WaitMenuToggles.Tooltip(SmithingSuite.Logic.WaitToggle.AlsoSmelt)),
                    "smelt entry carries the smelting hint", hint ?? "none");

                Click(ctx, SmeltId);
                yield return ScenarioStep.Ticks(2);
                CheckState(ctx, "toggle.smelt-off", settings, true, false);
                CheckEntries(ctx, "toggle.smelt-off-entries", SmithingOn, SmeltOff);

                Click(ctx, SmeltId);
                yield return ScenarioStep.Ticks(2);
                Click(ctx, SmithingId);
                yield return ScenarioStep.Ticks(2);
                CheckState(ctx, "toggle.smithing-off", settings, false, true);
                CheckEntries(ctx, "toggle.smithing-off-entries", SmithingOff, null);

                GameMenu menu = Campaign.Current.CurrentMenuContext?.GameMenu;
                ctx.Check("toggle.still-waiting", menu != null && menu.StringId == WaitMenuId && menu.IsWaitActive,
                    "the wait keeps running through the clicks", menu?.StringId ?? "no menu");

                List<ProofLine> lines = log.ProofLines().Where(l => l.Tag == "WAIT-TOGGLE").ToList();
                ctx.Check("toggle.proof", lines.Count == 5 && lines.All(l => l.Field("saved") == "yes"),
                    "five WAIT-TOGGLE lines, all saved", lines.Count.ToString());
            }
            finally
            {
                fixture.Restore(ctx);
                // The clicks wrote the settings file, so the restored values are written back too.
                SmithingSuiteMcmSettings restored = SmithingSuiteMcmSettings.Instance;
                if (restored != null)
                {
                    BaseSettingsProvider.Instance?.SaveSettings(restored);
                }

                TownFixture.LeaveTownNow();
            }
        }

        // The view model the menu on screen is drawn from: MapScreen -> menu view context -> menu view.
        private static GameMenuVM MenuViewModel()
        {
            ScreenBase screen = ScreenManager.TopScreen;
            object context = screen?.GetType().GetField("_menuViewContext", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(screen);
            var views = context?.GetType().GetProperty("MenuViews")?.GetValue(context) as IEnumerable;
            return views?.Cast<object>()
                .Select(v => v.GetType().GetProperty("GameMenuDataSource")?.GetValue(v) as GameMenuVM)
                .FirstOrDefault(vm => vm != null);
        }

        private static GameMenuItemVM Item(string optionId)
        {
            return MenuViewModel()?.ItemList.FirstOrDefault(i => i.OptionID == optionId);
        }

        private static string Localized(string raw)
        {
            return new TextObject(raw, null).ToString();
        }

        // A null expectation means the entry must not be in the list.
        private static void CheckEntries(IScenarioContext ctx, string check, string smithing, string smelt)
        {
            string expectedSmithing = smithing == null ? null : Localized(smithing);
            string expectedSmelt = smelt == null ? null : Localized(smelt);
            string actualSmithing = Item(SmithingId)?.Item;
            string actualSmelt = Item(SmeltId)?.Item;
            ctx.Check(check, MenuViewModel() != null && actualSmithing == expectedSmithing && actualSmelt == expectedSmelt,
                "smithing='" + (expectedSmithing ?? "absent") + "' smelt='" + (expectedSmelt ?? "absent") + "'",
                "smithing='" + (actualSmithing ?? "absent") + "' smelt='" + (actualSmelt ?? "absent") + "'"
                + (MenuViewModel() == null ? " (no GameMenuVM)" : string.Empty));
        }

        private static void CheckState(IScenarioContext ctx, string check, SmithingSuiteMcmSettings settings, bool smithing, bool smelt)
        {
            string path = SettingsPath();
            string json = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            bool ok = settings.WaitSmithingEnabled == smithing && settings.WaitSmithingAlsoSmelt == smelt
                && Holds(json, "WaitSmithingEnabled", smithing) && Holds(json, "WaitSmithingAlsoSmelt", smelt);
            ctx.Check(check, ok, "setting and file: smithing " + smithing + ", smelt " + smelt,
                "setting: smithing " + settings.WaitSmithingEnabled + ", smelt " + settings.WaitSmithingAlsoSmelt + "; file " + path);
        }

        private static bool Holds(string json, string name, bool value)
        {
            return Regex.IsMatch(json, "\"" + name + "\"\\s*:\\s*" + (value ? "true" : "false"));
        }

        private static void Click(IScenarioContext ctx, string optionId)
        {
            GameMenuItemVM item = Item(optionId);
            ctx.Check("toggle.click-" + optionId, item != null, "entry in the menu's item list", item?.Item ?? "absent");
            item?.ExecuteAction();
        }

        private static string SettingsPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "Mount and Blade II Bannerlord", "Configs", "ModSettings", "Global", "SmithingSuite", "SmithingSuite_v1.json");
        }
    }
}
