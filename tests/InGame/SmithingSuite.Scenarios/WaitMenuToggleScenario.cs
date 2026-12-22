using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using MCM.Abstractions;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-21: the two entries of the town wait menu. Starts with both settings off, enters the real "town_wait_menus"
    /// and clicks the entries through the engine (RunMenuOptionConsequence): the smelt entry is hidden until smithing is
    /// on, labels and settings follow each click, the settings file on disk changes, one WAIT-TOGGLE proof line per click
    /// and the wait keeps running. Not covered: a real mouse click, the look of the entries and the tooltip popup.
    /// </summary>
    public sealed class WaitMenuToggleScenario : IScenario
    {
        private const string WaitMenuId = "town_wait_menus";
        private const string SmithingId = "smithingsuite_wait_smithing";
        private const string SmeltId = "smithingsuite_wait_smelt";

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
                settings.WaitSmithingAlsoSmelt = false;
                SmithingSuiteMcmSettings.Apply();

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

                ctx.Check("toggle.off-entries", Shown(SmithingId) != null && Shown(SmeltId) == null,
                    "smithing entry shown, smelt entry hidden while off", Describe());

                ModLogTail log = ModLogTail.Begin();
                Click(ctx, SmithingId);
                yield return ScenarioStep.Ticks(2);
                ctx.Check("toggle.smithing-on", settings.WaitSmithingEnabled && !settings.WaitSmithingAlsoSmelt && Shown(SmeltId) != null,
                    "smithing on, smelt still off, smelt entry shown", Describe());
                ctx.Check("toggle.saved", SavedFileContains("\"WaitSmithingEnabled\": true"),
                    "settings file holds WaitSmithingEnabled true", SettingsPath());

                Click(ctx, SmeltId);
                yield return ScenarioStep.Ticks(2);
                GameMenuOption smelt = Shown(SmeltId);
                string hint = smelt?.Tooltip?.ToString() ?? string.Empty;
                ctx.Check("toggle.smelt-on", settings.WaitSmithingAlsoSmelt && hint.Length > 0,
                    "smelt on, entry has its tooltip", Describe() + " | " + hint);

                Click(ctx, SmithingId);
                yield return ScenarioStep.Ticks(2);
                ctx.Check("toggle.smithing-off", !settings.WaitSmithingEnabled && Shown(SmeltId) == null,
                    "smithing off again, smelt entry hidden", Describe());

                GameMenu menu = Campaign.Current.CurrentMenuContext?.GameMenu;
                ctx.Check("toggle.still-waiting", menu != null && menu.StringId == WaitMenuId && menu.IsWaitActive,
                    "the wait keeps running through the clicks", menu?.StringId ?? "no menu");

                List<ProofLine> lines = log.ProofLines().Where(l => l.Tag == "WAIT-TOGGLE").ToList();
                ctx.Check("toggle.proof", lines.Count == 3 && lines.All(l => l.Field("saved") == "yes"),
                    "three WAIT-TOGGLE lines, all saved", lines.Count.ToString());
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

        private static int IndexOf(string optionId)
        {
            GameMenu menu = Campaign.Current.CurrentMenuContext?.GameMenu;
            for (int i = 0; menu != null && i < menu.MenuItemAmount; i++)
            {
                if (menu.GetMenuOptionIdString(i) == optionId)
                {
                    return i;
                }
            }

            return -1;
        }

        // The option when its condition holds (what the menu draws), else null.
        private static GameMenuOption Shown(string optionId)
        {
            var context = Campaign.Current.CurrentMenuContext;
            int index = IndexOf(optionId);
            return index >= 0 && context.GameMenu.GetMenuOptionConditionsHold(Game.Current, context, index)
                ? context.GameMenu.GetGameMenuOption(index)
                : null;
        }

        private static void Click(IScenarioContext ctx, string optionId)
        {
            var context = Campaign.Current.CurrentMenuContext;
            int index = IndexOf(optionId);
            ctx.Check("toggle.click-" + optionId, index >= 0 && Shown(optionId) != null, "entry present and shown", Describe());
            if (index >= 0)
            {
                context.GameMenu.RunMenuOptionConsequence(context, index);
            }
        }

        private static string Describe()
        {
            return "smithing='" + (Shown(SmithingId)?.Text.ToString() ?? "hidden") + "' smelt='" + (Shown(SmeltId)?.Text.ToString() ?? "hidden") + "'";
        }

        private static string SettingsPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "Mount and Blade II Bannerlord", "Configs", "ModSettings", "Global", "SmithingSuite", "SmithingSuite_v1.json");
        }

        private static bool SavedFileContains(string text)
        {
            string path = SettingsPath();
            return File.Exists(path) && File.ReadAllText(path).Contains(text);
        }
    }
}
