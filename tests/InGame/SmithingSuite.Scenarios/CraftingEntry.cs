using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bannerlord.UIExtenderEx.ViewModels;
using SmithingSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting;
using TaleWorlds.Core;
using TaleWorlds.Engine.GauntletUI;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>The live crafting screen: the screen, its view model, our mixin on it and its widget root.</summary>
    internal sealed class CraftingRef
    {
        public ScreenBase Screen;
        public CraftingVM Vm;
        public CraftingOverviewMixin Mixin;
        public Widget Root;

        public bool IsUp => Screen != null && Vm != null && Mixin != null && Root != null;
    }

    /// <summary>Outcome of <see cref="CraftingEntry.Press(System.Func{Widget}, string, bool, ClickResult)"/>.</summary>
    internal sealed class ClickResult
    {
        public bool Clicked;
        public string Note = "not attempted";
    }

    /// <summary>
    /// How the overview scenarios reach the Smithy overview since SPEC-SLICE10: the player's path. The crafting
    /// screen is opened through vanilla's own "town_smithy" town option (condition checked, then
    /// <c>RunMenuOptionConsequence</c>), our button is found in the live widget tree and clicked through the
    /// widget's own click handler. Shared by <see cref="OverviewWindowScenario"/>.
    /// </summary>
    internal static class CraftingEntry
    {
        public const int WaitTicks = 180;
        public const string ButtonId = "SmithingSuiteOverviewButton";
        private const string SmithyOptionId = "town_smithy";

        /// <summary>
        /// Makes sure the crafting screen is on top: a no-op if it already is, otherwise runs vanilla's
        /// "town_smithy" option and polls for the screen and our mixin. Fills <paramref name="result"/> (IsUp false on failure).
        /// </summary>
        public static IEnumerable<ScenarioStep> Enter(IScenarioContext ctx, string prefix, CraftingRef result)
        {
            Fill(result);
            if (result.IsUp)
            {
                yield break;
            }

            MenuContext context = Campaign.Current.CurrentMenuContext;
            GameMenu menu = context == null ? null : context.GameMenu;
            int index = -1;
            for (int i = 0; menu != null && i < menu.MenuItemAmount; i++)
            {
                if (menu.GetMenuOptionIdString(i) == SmithyOptionId)
                {
                    index = i;
                    break;
                }
            }

            ctx.Check(prefix + ".smithy-option", index >= 0, "the town menu has vanilla's '" + SmithyOptionId + "' option",
                index >= 0 ? "index " + index : (menu == null ? "no menu" : "missing in " + menu.StringId));
            if (index < 0)
            {
                yield break;
            }

            bool holds = menu.GetMenuOptionConditionsHold(Game.Current, context, index);
            bool enabled = menu.GetGameMenuOption(index).IsEnabled;
            ctx.Check(prefix + ".smithy-option-usable", holds && enabled, "'" + SmithyOptionId + "' condition holds and it is enabled",
                "condition " + holds + ", enabled " + enabled);
            if (!(holds && enabled))
            {
                yield break;
            }

            menu.RunMenuOptionConsequence(context, index);
            for (int tick = 0; tick < WaitTicks && !result.IsUp; tick++)
            {
                yield return ScenarioStep.Ticks(1);
                Fill(result);
            }

            ctx.Check(prefix + ".crafting-up", result.IsUp, "GauntletCraftingScreen on top with CraftingOverviewMixin attached and a widget root",
                result.IsUp ? "ok" : "not ready after " + WaitTicks + " ticks, top screen: " + (ScreenManager.TopScreen?.GetType().Name ?? "null")
                    + ", mixin " + (result.Mixin != null) + ", root " + (result.Root != null));
            if (result.IsUp)
            {
                // Let the bindings create the widgets (and the list rows) before anyone looks at the tree.
                yield return ScenarioStep.Ticks(5);
            }
        }

        /// <summary>Reads the crafting screen state from <see cref="ScreenManager.TopScreen"/> (all null when it is not on top).</summary>
        public static void Fill(CraftingRef result)
        {
            ScreenBase top = ScreenManager.TopScreen;
            result.Screen = null;
            result.Vm = null;
            result.Mixin = null;
            result.Root = null;
            if (top == null || top.GetType().Name != "GauntletCraftingScreen")
            {
                return;
            }

            FieldInfo field = top.GetType().GetField("_dataSource", BindingFlags.Instance | BindingFlags.NonPublic);
            CraftingVM vm = field == null ? null : field.GetValue(top) as CraftingVM;
            if (vm == null)
            {
                return;
            }

            result.Screen = top;
            result.Vm = vm;
            result.Mixin = ViewModelMixins.Get<CraftingOverviewMixin>(vm);
            result.Root = FindRoot(top);
        }

        public static Widget FindRoot(ScreenBase screen)
        {
            for (int i = 0; screen != null && i < screen.Layers.Count; i++)
            {
                GauntletLayer layer = screen.Layers[i] as GauntletLayer;
                if (layer != null && layer.UIContext != null && layer.UIContext.Root != null)
                {
                    return layer.UIContext.Root;
                }
            }

            return null;
        }

        /// <summary>
        /// A real click: the protected <c>ButtonWidget.HandleClick()</c>, the method the mouse-release path calls. It runs
        /// the widget's click handlers and fires the "Click" event, which the binding turns into the VM command
        /// (<c>Command.Click</c>). It returns before a disabled button would act (HandleClick itself checks IsDisabled).
        /// The mouse path (hit test, press and release timing) is not simulated: the rig has no input injection.
        /// </summary>
        public static bool Click(Widget button)
        {
            MethodInfo handle = typeof(ButtonWidget).GetMethod("HandleClick", BindingFlags.Instance | BindingFlags.NonPublic);
            if (handle == null || !(button is ButtonWidget))
            {
                return false;
            }

            handle.Invoke(button, null);
            // A disabled button does nothing (HandleClick returns first), so it is no click the mod could log.
            if (!button.IsDisabled)
            {
                Clicks.Add(button.Id);
            }

            return true;
        }

        /// <summary>
        /// Widget id of every real click this process made through <see cref="Click"/>, in order. The proof-log checks
        /// compare a scenario's slice of it with the UI/ADVISOR lines the mod wrote (<see cref="ModLogTail"/>).
        /// </summary>
        public static readonly List<string> Clicks = new List<string>();

        /// <summary>Ticks a button may take to become visible (and enabled) before <see cref="Press(Func{Widget}, string, bool, ClickResult)"/> gives up.</summary>
        public const int ButtonWaitTicks = 60;

        /// <summary>
        /// The rig rule for our own buttons (T-0627): wait (bounded) until <paramref name="find"/> yields a visible - and, if asked,
        /// enabled - widget, then click it with <see cref="Click"/>. A button that never becomes ready is reported in
        /// <paramref name="result"/>, not clicked. Vanilla buttons (CraftingVM.ExecuteSwitchTo*, ExecuteCancel, SmeltingVM item
        /// selection) may stay direct VM calls.
        /// </summary>
        public static IEnumerable<ScenarioStep> Press(Func<Widget> find, string label, bool requireEnabled, ClickResult result)
        {
            Widget button = null;
            for (int tick = 0; tick < ButtonWaitTicks; tick++)
            {
                button = find();
                if (button != null && button.IsVisible && (!requireEnabled || button.IsEnabled))
                {
                    break;
                }

                button = null;
                yield return ScenarioStep.Ticks(1);
            }

            if (button == null)
            {
                result.Note = label + " not visible" + (requireEnabled ? " and enabled" : string.Empty) + " after " + ButtonWaitTicks + " ticks";
                yield break;
            }

            result.Clicked = Click(button);
            result.Note = label + (result.Clicked ? " clicked" : " not clickable");
        }

        /// <summary><see cref="Press(Func{Widget}, string, bool, ClickResult)"/> for the button with this id in the live tree below <paramref name="root"/>.</summary>
        public static IEnumerable<ScenarioStep> Press(Widget root, string id, bool requireEnabled, ClickResult result)
        {
            return Press(() => root.FindChild(id, true), id, requireEnabled, result);
        }

        /// <summary>The widget's rectangle in screen pixels.</summary>
        public static void Rect(Widget w, out float left, out float top, out float right, out float bottom)
        {
            var p = w.GlobalPosition;
            left = p.X;
            top = p.Y;
            right = p.X + w.Size.X;
            bottom = p.Y + w.Size.Y;
        }

        /// <summary>
        /// The overlap rule of AC-E2. A "vanilla widget that must stay uncovered" is any widget of the crafting layer that
        /// (a) is recursively visible, (b) has a size above 0 in both axes, (c) is a leaf (no children) or a ButtonWidget,
        /// (d) draws or takes input: a ButtonWidget, a TextWidget with text, a widget with a Sprite or a BrushWidget with a
        /// brush (invisible spacers, hit-test frames and scene anchors are not content), (e) is not our button's wrapper,
        /// an ancestor or a descendant of it, and (f) is not a full-screen backdrop (width and height both at least 90 %
        /// of the root's). It overlaps when the rectangles share more than 1 px in both axes. Returns the offenders.
        /// </summary>
        public static List<string> OverlappingWidgets(Widget root, Widget wrapper)
        {
            var offenders = new List<string>();
            float wl, wt, wr, wb;
            Rect(wrapper, out wl, out wt, out wr, out wb);
            foreach (Widget w in root.GetAllChildrenRecursive())
            {
                if (IsRelated(w, wrapper) || !w.IsRecursivelyVisible() || w.Size.X <= 0 || w.Size.Y <= 0)
                {
                    continue;
                }

                if (!(w.ChildCount == 0 || w is ButtonWidget) || !DrawsOrInteracts(w))
                {
                    continue;
                }

                if (w.Size.X >= 0.9f * root.Size.X && w.Size.Y >= 0.9f * root.Size.Y)
                {
                    continue;
                }

                float l, t, r, b;
                Rect(w, out l, out t, out r, out b);
                if (Math.Min(r, wr) - Math.Max(l, wl) > 1f && Math.Min(b, wb) - Math.Max(t, wt) > 1f)
                {
                    offenders.Add(PathOf(w) + " [" + (int)l + "," + (int)t + "," + (int)r + "," + (int)b + "]");
                }
            }

            return offenders;
        }

        private static bool DrawsOrInteracts(Widget w)
        {
            if (w is ButtonWidget || w.Sprite != null || w is BrushWidget)
            {
                return true;
            }

            TextWidget text = w as TextWidget;
            return text != null && !string.IsNullOrEmpty(text.Text);
        }

        private static bool IsRelated(Widget w, Widget wrapper)
        {
            for (Widget p = w; p != null; p = p.ParentWidget)
            {
                if (p == wrapper)
                {
                    return true; // the wrapper or a descendant
                }
            }

            for (Widget p = wrapper; p != null; p = p.ParentWidget)
            {
                if (p == w)
                {
                    return true; // an ancestor
                }
            }

            return false;
        }

        private static string PathOf(Widget w)
        {
            var parts = new List<string>();
            for (Widget p = w; p != null && parts.Count < 4; p = p.ParentWidget)
            {
                parts.Add(string.IsNullOrEmpty(p.Id) ? p.GetType().Name : p.Id);
            }

            return string.Join("<", parts);
        }
    }
}
