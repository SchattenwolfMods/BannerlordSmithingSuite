using SmithingSuite.Logic;
using SmithingSuite.Integration;
using SmithingSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Core;
using TaleWorlds.MountAndBlade;

namespace SmithingSuite
{
    /// <summary>
    /// Module entry point. Registers <see cref="SmithingBehavior"/> (the one-click town-menu run)
    /// and <see cref="TravelStaminaBehavior"/> (Slice 6's hourly travel-recovery balance change)
    /// for campaign games. MCM settings (<see cref="SmithingSuiteMcmSettings"/>) need no explicit
    /// registration here - <c>AttributeGlobalSettings</c> self-registers - and are bridged into
    /// <see cref="SmithingSuiteConfig"/> on each town-menu run, not here.
    /// </summary>
    public class SmithingSuiteSubModule : MBSubModuleBase
    {
        protected override void OnSubModuleLoad()
        {
            base.OnSubModuleLoad();

            // Before MCM saves and drops the values that left the mod options: the one-time move into the settings file.
            UserSettings.Load();

            // UIExtenderEx registration is pure reflection + flag flips, safe this early (SPEC-
            // SLICE4-5.md Slice 5, TODO 11) - guarded internally so a missing/incompatible
            // UIExtenderEx cannot stop the rest of the mod from loading (AC15).
            UiExtensionBridge.Register();

            // Shift / Ctrl on the smelt and refine button (Slice 16): the real key reader; scenarios override it.
            ModifierKeys.Source = new EngineModifierKeys();

            // Hold Enter to repeat (Slice 18): the real Enter reader; scenarios override it.
            ConfirmKey.Source = new EngineConfirmKey();
        }

        protected override void OnBeforeInitialModuleScreenSetAsRoot()
        {
            base.OnBeforeInitialModuleScreenSetAsRoot();
            UserSettings.OnMainMenu();
        }

        public override void OnGameInitializationFinished(Game game)
        {
            base.OnGameInitializationFinished(game);
            if (game.GameType is Campaign)
            {
                UserSettings.ShowProblems();
            }
        }

        /// <summary>
        /// The per-frame tick of hold Enter (SPEC-SLICE18 D7): forwards to the controller of the open crafting screen, if any.
        /// <see cref="HoldEnterController"/> uses no UIExtenderEx type, so this stays safe when UIExtenderEx is missing.
        /// </summary>
        protected override void OnApplicationTick(float dt)
        {
            base.OnApplicationTick(dt);
            HoldEnterController.TickActive(dt);
            WeaponDesignAdvisorMixin.TickActive();
        }

        protected override void InitializeGameStarter(Game game, IGameStarter gameStarterObject)
        {
            if (game.GameType is Campaign)
            {
                CampaignGameStarter campaignGameStarter = (CampaignGameStarter)gameStarterObject;
                campaignGameStarter.AddBehavior(new SmithingBehavior(new SmithingConnector()));
                campaignGameStarter.AddBehavior(new TravelStaminaBehavior());
                campaignGameStarter.AddBehavior(new WaitSmithingBehavior(new SmithingConnector()));

                campaignGameStarter.AddBehavior(new ProofDayBehavior());

                // Session header + CONFIG line: written even with every logging switch off, so any log shows which
                // build ran, with which settings.
                ProofLog.SessionStart(!UiExtensionBridge.RegistrationFailed);
            }
        }
    }
}
