using System;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.InputSystem;
using TaleWorlds.Library;
using TaleWorlds.MountAndBlade;
using TaleWorlds.ScreenSystem;

namespace SmithingSuite.UI.Overview
{
    /// <summary>
    /// The Smithy overview window (SPEC-SLICE8-UI Part 1B). Same pattern as CompanionManagementSuite's
    /// roster screen: pushed onto the screen stack, one focus layer, Esc closes, finalize cleans up.
    /// Closing executes nothing - only the Execute button does.
    /// </summary>
    public sealed class SmithyOverviewScreen : ScreenBase
    {
        private readonly ISmithingConnector _connector;
        private readonly ISmithingTrace _trace;
        private readonly string _settlementName;
        private GauntletLayer _layer;
        private SmithyOverviewVM _dataSource;
        private bool _initFailed;
        private bool _layerAdded;

        private SmithyOverviewScreen(ISmithingConnector connector, ISmithingTrace trace, string settlementName)
        {
            _connector = connector;
            _trace = trace;
            _settlementName = settlementName;
        }

        /// <summary>Open the overview, unless it is already on top.</summary>
        public static void Open(ISmithingConnector connector, ISmithingTrace trace, string settlementName)
        {
            if (Campaign.Current == null || ScreenManager.TopScreen is SmithyOverviewScreen)
            {
                return;
            }

            SmithingLog.Line("SmithyOverviewScreen: opening");
            var screen = new SmithyOverviewScreen(connector, trace, settlementName);
            try
            {
                ScreenManager.PushScreen(screen);
            }
            catch
            {
                CloseIfOpen();
                throw;
            }

            // OnInitialize swallows its own failure (it runs inside PushScreen, which still activates the
            // screen afterwards), so the screen is taken off the stack here, once the push is complete.
            if (screen._initFailed)
            {
                CloseIfOpen();
            }
        }

        /// <summary>Pops the overview if it is the top screen; never leaves a half-built one on the stack.</summary>
        public static void CloseIfOpen()
        {
            if (ScreenManager.TopScreen is SmithyOverviewScreen)
            {
                ScreenManager.PopScreen();
            }
        }

        protected override void OnInitialize()
        {
            base.OnInitialize();

            try
            {
                _dataSource = new SmithyOverviewVM(_connector, _trace, _settlementName, Close);

                _layer = new GauntletLayer("GauntletLayer", 4000, false);
                _layer.LoadMovie("SmithingSuiteOverview", _dataSource);

                // Without the generic panel category the Escape key is not delivered as a hotkey.
                _layer.Input.RegisterHotKeyCategory(HotKeyManager.GetCategory("GenericPanelGameKeyCategory"));
                _layer.InputRestrictions.SetInputRestrictions(true, InputUsageMask.All);
                _layer.IsFocusLayer = true;

                AddLayer(_layer);
                _layerAdded = true;
                ScreenManager.TrySetFocus(_layer);
            }
            catch (Exception ex)
            {
                // A screen without a layer would sit on the stack unclosable; Open() pops it.
                SmithingLog.Error("SmithyOverviewScreen.OnInitialize: could not build the window - " + ex);
                _initFailed = true;
                ReleaseLayer();
                _dataSource?.OnFinalize();
                _dataSource = null;
                _connector.Report(OverviewTextRenderer.StatusFailed);
            }
        }

        protected override void OnFrameTick(float dt)
        {
            base.OnFrameTick(dt);

            if (_layer != null && _layer.Input.IsHotKeyReleased("Exit"))
            {
                Close();
            }
        }

        protected override void OnFinalize()
        {
            ReleaseLayer();

            _dataSource?.OnFinalize();
            _dataSource = null;

            base.OnFinalize();
        }

        // Gives focus back before the layer goes, as vanilla screens do.
        private void ReleaseLayer()
        {
            if (_layer == null)
            {
                return;
            }

            if (_layerAdded)
            {
                _layer.IsFocusLayer = false;
                ScreenManager.TryLoseFocus(_layer);
                RemoveLayer(_layer);
                _layerAdded = false;
            }

            _layer = null;
        }

        private void Close()
        {
            if (ScreenManager.TopScreen == this)
            {
                ScreenManager.PopScreen();
            }
        }
    }
}
