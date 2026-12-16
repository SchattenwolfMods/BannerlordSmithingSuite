using System.Collections.Generic;
using System.Linq;
using Bannerlord.UIExtenderEx.ViewModels;
using SmithingSuite.Logic;
using SmithingSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.Core;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>Shared by the Slice 16 scenarios (smithing.bulk-refine, smithing.bulk-smelt).</summary>
    internal static class BulkScenarioSupport
    {
        public const string MainButtonId = "MainActionButtonWidget";
        public const string HintId = "SmithingSuiteBulkHint";
        private const int CleanupLoopCap = 5;

        /// <summary>
        /// A real click on the vanilla main action button (hit-tested through <see cref="CraftingEntry.Press(Widget, string, bool, ClickResult)"/>)
        /// with the modifier state set through <see cref="ModifierKeys.Override"/>; the override is cleared again afterwards.
        /// </summary>
        public static IEnumerable<ScenarioStep> ClickMain(IScenarioContext ctx, string name, CraftingRef crafting, BulkModifier modifier)
        {
            ModifierKeys.Override = ModifierKeys.Fixed(modifier);
            var result = new ClickResult();
            try
            {
                foreach (ScenarioStep step in CraftingEntry.Press(crafting.Root, MainButtonId, true, result))
                {
                    yield return step;
                }
            }
            finally
            {
                ModifierKeys.Override = null;
            }

            ctx.Check(name + ".clicked", result.Clicked, "a real click on " + MainButtonId + " with " + modifier + " held", result.Note);
        }

        /// <summary>The hint widget the prefab patch adds to the main button: found, recursively visible, sized, and a child of the button.</summary>
        public static void CheckHintWidget(IScenarioContext ctx, string prefix, CraftingRef crafting)
        {
            Widget button = crafting.Root.FindChild(MainButtonId, true);
            Widget hint = crafting.Root.FindChild(HintId, true);
            bool ok = button != null && hint != null && ReferenceEquals(hint.ParentWidget, button) && hint.IsRecursivelyVisible()
                && hint.Size.X > 0 && hint.Size.Y > 0 && hint.Size.X <= button.Size.X + 1 && hint.Size.Y <= button.Size.Y + 1;
            GeometryChecks.CheckWithin(ctx, "geometry.main-button-hint-inside", hint, button);
            ctx.Check(prefix + ".hint-widget", ok, HintId + " is a visible child of " + MainButtonId + ", sized within the button",
                hint == null || button == null ? "button " + (button != null) + ", hint " + (hint != null)
                    : "parent " + (hint.ParentWidget == null ? "null" : hint.ParentWidget.Id) + ", visible " + hint.IsRecursivelyVisible()
                        + ", size " + hint.Size.X + "x" + hint.Size.Y + " in " + button.Size.X + "x" + button.Size.Y);
        }

        /// <summary>The tooltip as the player sees it on hover: the VM's begin-hint command shows the vanilla hint; the caller screenshots it.</summary>
        public static BulkActionMixin Mixin(CraftingRef crafting)
        {
            return ViewModelMixins.Get<BulkActionMixin>(crafting.Vm);
        }

        /// <summary>The BULK proof lines written since the tail began, parsed.</summary>
        public static List<ProofLine> BulkLines(ModLogTail tail)
        {
            return tail.ProofLines("BULK");
        }

        public static string Describe(IEnumerable<ProofLine> lines)
        {
            return string.Join(" | ", lines.Select(l => l.Raw).Take(4));
        }

        /// <summary>Pops the crafting state if a failed step left it open (synchronously, capped), for the finally block.</summary>
        public static void PopCrafting()
        {
            for (int pops = 0; pops < CleanupLoopCap && Game.Current.GameStateManager.ActiveState is CraftingState; pops++)
            {
                Game.Current.GameStateManager.PopState();
            }
        }

        public static IEnumerable<ScenarioStep> CloseCrafting(IScenarioContext ctx, CraftingRef crafting)
        {
            CraftingEntry.Fill(crafting);
            if (crafting.Vm == null)
            {
                ctx.Check("cleanup.crafting-closed", false, "the crafting screen is still up at the end", "top " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
                yield break;
            }

            crafting.Vm.ExecuteCancel();
            for (int tick = 0; tick < CraftingEntry.WaitTicks && !(Game.Current.GameStateManager.ActiveState is MapState); tick++)
            {
                yield return ScenarioStep.Ticks(1);
            }

            bool onMap = Game.Current.GameStateManager.ActiveState is MapState;
            ctx.Check("cleanup.crafting-closed", onMap, "MapState active after closing the crafting screen",
                Game.Current.GameStateManager.ActiveState?.GetType().Name ?? "null");
        }
    }
}
