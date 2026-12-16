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
        private readonly Action<bool> _onClosed;

        private SmithyOverviewScreen(ISmithingConnector connector, ISmithingTrace trace, string settlementName, Action<bool> onClosed)
        {
            _connector = connector;
            _trace = trace;
            _settlementName = settlementName;
            _onClosed = onClosed;
        }

        /// <summary>
        /// Open the overview, unless it is already on top. <paramref name="onClosed"/> runs when the window is
        /// closed by the player (Close button, Esc), after the screen below has its focus back, with whether a run
        /// happened in the window - never when the
        /// engine pops the screen (load game, state change) and never from OnFinalize (SPEC-SLICE10 R-W1).
        /// </summary>
        public static void Open(ISmithingConnector connector, ISmithingTrace trace, string settlementName, Action<bool> onClosed = null)
        {
            if (Campaign.Current == null || ScreenManager.TopScreen is SmithyOverviewScreen)
            {
                return;
            }

            SmithingLog.Line("SmithyOverviewScreen: opening");
            var screen = new SmithyOverviewScreen(connector, trace, settlementName, onClosed);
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
            else
            {
                ProofLog.Event("UI", "window", "overview", "result", "opened", "from", "crafting-button");
            }
        }

        /// <summary>Pops the overview if it is the top screen; never leaves a half-built one on the stack.</summary>
        public static void CloseIfOpen()
        {
            if (ScreenManager.TopScreen is SmithyOverviewScreen)
            {
                PopAndRestoreFocus();
            }
        }

        private static void PopAndRestoreFocus()
        {
            ScreenManager.PopScreen();
            RestoreFocusBelow();
        }

        protected override void OnInitialize()
        {
            base.OnInitialize();

            try
            {
                _dataSource = new SmithyOverviewVM(_connector, _trace, _settlementName, CloseBy);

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

        // The Esc path (frame tick); the rig calls it by name through reflection.
        private void Close()
        {
            CloseBy("esc");
        }

        // How is the closing button's prefab id (CloseButton, CornerCloseButton) or "esc", for the proof log.
        private void CloseBy(string how)
        {
            if (ScreenManager.TopScreen != this)
            {
                return;
            }

            // Read before the pop: the engine may finalize the screen (and the data source) during it.
            bool ranAny = _dataSource != null && _dataSource.RunCount > 0;
            ProofLog.Event("UI", "window", "overview", "result", "closed", how == "esc" ? "via" : "button", how, "ran", ranAny ? "yes" : "no");
            PopAndRestoreFocus();

            if (_onClosed == null)
            {
                return;
            }

            try
            {
                _onClosed(ranAny);
            }
            catch (Exception ex)
            {
                // The window is already gone; a failing follow-up (the crafting screen refresh) must not escape
                // into the click handler or the frame tick.
                SmithingLog.Error("SmithyOverviewScreen.Close: the on-closed action failed - " + ex);
            }
        }

        // PushScreen deactivated the screen below (its layers lost focus) and PopScreen does not give focus back
        // for a screen without an OnActivate of its own (GauntletCraftingScreen). Same rule as MapScreen.OnActivate:
        // the last active focus layer of the new top screen takes it (SPEC-SLICE10 R-C1).
        private static void RestoreFocusBelow()
        {
            try
            {
                ScreenBase top = ScreenManager.TopScreen;
                for (int i = top == null ? -1 : top.Layers.Count - 1; i >= 0; i--)
                {
                    ScreenLayer layer = top.Layers[i];
                    if (layer.IsActive && layer.IsFocusLayer)
                    {
                        ScreenManager.TrySetFocus(layer);
                        return;
                    }
                }
            }
            catch (Exception ex)
            {
                SmithingLog.Error("SmithyOverviewScreen.RestoreFocusBelow: could not restore focus - " + ex);
            }
        }
    }
}
