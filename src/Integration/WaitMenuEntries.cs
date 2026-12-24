using System;
using SmithingSuite.Config;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Localization;

namespace SmithingSuite.Integration
{
    /// <summary>
    /// The entries of vanilla's "Wait here for some time" menu (town_wait_menus) that show and switch smithing while
    /// waiting. Only that menu: it is where the feature acts and it holds a single vanilla option, while the "town"
    /// menu is already long. Castles use the same menu id, hence the town check. A click writes the MCM setting; the
    /// hourly tick of <see cref="WaitSmithingBehavior"/> reads it from there. Rules: <see cref="WaitMenuToggles"/>.
    /// </summary>
    internal static class WaitMenuEntries
    {
        private const string MenuId = "town_wait_menus";
        private const string LeaveOptionId = "wait_leave";
        internal const string SmithingOptionId = "smithingsuite_wait_smithing";
        internal const string AlsoSmeltOptionId = "smithingsuite_wait_smelt";

        public static void Register(CampaignGameStarter starter)
        {
            if (starter == null)
            {
                return;
            }

            try
            {
                // Above "Stop waiting"; -1 appends when that option cannot be found.
                int index = IndexOfLeave(starter);
                Add(starter, SmithingOptionId, WaitToggle.Smithing, index);
                Add(starter, AlsoSmeltOptionId, WaitToggle.AlsoSmelt, index < 0 ? index : index + 1);
            }
            catch (Exception ex)
            {
                SmithingLog.Error("WaitMenuEntries: could not add the wait menu entries - " + ex);
            }
        }

        private static int IndexOfLeave(CampaignGameStarter starter)
        {
            GameMenu menu = starter.GetPresumedGameMenu(MenuId);
            if (menu != null)
            {
                int position = 0;
                foreach (GameMenuOption option in menu.MenuOptions)
                {
                    if (option.IdString == LeaveOptionId)
                    {
                        return position;
                    }

                    position++;
                }
            }

            return -1;
        }

        private static void Add(CampaignGameStarter starter, string optionId, WaitToggle which, int index)
        {
            starter.AddGameMenuOption(MenuId, optionId, WaitMenuToggles.Label(which, false),
                args => Condition(args, which), args => Consequence(args, which), false, index, false);
        }

        private static bool Condition(MenuCallbackArgs args, WaitToggle which)
        {
            try
            {
                Settlement settlement = Settlement.CurrentSettlement;
                bool smithingOn = SmithingSuiteConfig.WaitSmithingEnabled;
                if (!WaitMenuToggles.IsVisible(which, UserSettings.IsLoaded, settlement != null && settlement.IsTown, smithingOn))
                {
                    return false;
                }

                bool on = which == WaitToggle.Smithing ? smithingOn : SmithingSuiteConfig.WaitSmithingAlsoSmelt;
                // args.Text is the option's own text object. It keeps the tokens of its first rendering, so a new value
                // only shows after CacheTokens().
                args.Text.Value = WaitMenuToggles.Label(which, on);
                args.Text.CacheTokens();
                args.Tooltip = new TextObject(WaitMenuToggles.Tooltip(which), null);
                args.optionLeaveType = GameMenuOption.LeaveType.Craft;
                return true;
            }
            catch (Exception ex)
            {
                SmithingLog.Error("WaitMenuEntries: condition of " + which + " failed - " + ex);
                return false;
            }
        }

        private static void Consequence(MenuCallbackArgs args, WaitToggle which)
        {
            try
            {
                if (!UserSettings.IsLoaded)
                {
                    return;
                }

                bool saved = WaitMenuToggles.Flip(new SettingsFileStore(), which);
                ProofLog.Event("WAIT-TOGGLE",
                    "clicked", which == WaitToggle.Smithing ? "smithing" : "smelt",
                    "smithing", ProofFormat.OnOff(SmithingSuiteConfig.WaitSmithingEnabled),
                    "smelt", ProofFormat.OnOff(SmithingSuiteConfig.WaitSmithingAlsoSmelt),
                    "saved", saved ? "yes" : "no");

                // Redraws labels and shows or hides the smelt entry; the wait itself is not touched.
                Campaign.Current.GameMenuManager.RefreshMenuOptions(args.MenuContext);
            }
            catch (Exception ex)
            {
                SmithingLog.Error("WaitMenuEntries: switching " + which + " failed - " + ex);
            }
        }

        // The switches live in SmithingSuite.ingame.json. A switch that cannot be saved still counts for this session.
        private sealed class SettingsFileStore : IWaitToggleStore
        {
            public bool Smithing
            {
                get => SmithingSuiteConfig.WaitSmithingEnabled;
                set => SmithingSuiteConfig.WaitSmithingEnabled = value;
            }

            public bool AlsoSmelt
            {
                get => SmithingSuiteConfig.WaitSmithingAlsoSmelt;
                set => SmithingSuiteConfig.WaitSmithingAlsoSmelt = value;
            }

            public bool Save()
            {
                bool smithing = UserSettings.SetInGame(SmithingSuiteUserSettings.WaitSmithing, Smithing);
                bool smelt = UserSettings.SetInGame(SmithingSuiteUserSettings.WaitAlsoSmelt, AlsoSmelt);
                return smithing && smelt;
            }
        }
    }
}
