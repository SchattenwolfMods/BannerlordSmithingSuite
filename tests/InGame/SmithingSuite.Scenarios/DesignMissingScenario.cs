using System;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Integration;
using Bannerlord.UIExtenderEx.ViewModels;
using SmithingSuite.Logic;
using SmithingSuite.UI;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.GauntletUI.BaseTypes;
using TaleWorlds.Library;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-17 (SPEC-SLICE17 AC2): "what this design is missing" and "Refine missing", in game, on the forging tab.
    /// The current design's cost is read from the material bar (the red "-n" numbers). The stock is then set so the
    /// lowest iron tier of that design (Iron2 or higher; Iron1 if nothing above is needed) is two short, with plenty of
    /// the tier below, charcoal 5 (reserve pinned to 5) and every other material exactly at the design's need - the
    /// player's case (2 Wrought short, 5 charcoal) on whatever design the screen shows. Checks: the line (EN) names
    /// exactly what is missing; geometry (line, text and button inside their panel, the panel inside the screen, clear
    /// of the material bar's items and change numbers, the smith card and the overview button); the ONE screenshot
    /// <c>design-missing-line</c> before the click; a real click on the button, the reserve inquiry (when the plan takes
    /// charcoal below the reserve) answered with its Yes delegate; afterwards the stock covers the design, vanilla's
    /// main action is enabled, nothing more than the planned steps was refined, and the proof log holds the
    /// <c>UI button=smithingsuite_refine_missing</c>, <c>RUN source=design-missing</c>, <c>REFINE ... why=design need=</c> and
    /// <c>RUN-END</c> lines. Own rig suite SMNEED (the SM suite is at the screenshot cap). Settings, roster and
    /// stamina are restored on every path.
    /// </summary>
    public sealed class DesignMissingScenario : IScenario
    {
        private const int Reserve = 5;
        private const string PanelId = "SmithingSuiteDesignMissingPanel";
        private const string TextId = "SmithingSuiteDesignMissingText";
        private const string ButtonId = "SmithingSuiteRefineMissingButton";

        public string Id => "smithing.design-missing";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            int reserveBefore = 0;
            bool changedSettings = false;
            SmithingSuiteMcmSettings settings = null;
            InquiryData shown = null;
            Action<InquiryData, bool, bool> capture = (data, pause, prioritize) => shown = data;
            InformationManager.OnShowInquiry += capture;
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                settings = fixture.Settings;
                reserveBefore = SmithingSuiteConfig.CharcoalReserve;
                changedSettings = true;
                SmithingSuiteConfig.CharcoalReserve = Reserve;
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

                yield return ScenarioStep.Ticks(5);
                var crafting = new CraftingRef();
                foreach (ScenarioStep step in CraftingEntry.Enter(ctx, "design", crafting))
                {
                    yield return step;
                }

                if (!crafting.IsUp)
                {
                    yield break;
                }

                crafting.Vm.ExecuteSwitchToCrafting();
                yield return ScenarioStep.Ticks(3);

                // The design's need: the red numbers above the material bar.
                var cost = new MaterialStock();
                foreach (var item in crafting.Vm.PlayerCurrentMaterials)
                {
                    cost.Set((int)item.ResourceMaterial, item.ResourceChangeAmount < 0 ? -item.ResourceChangeAmount : 0);
                }

                ctx.Log("design cost (Ore..Charcoal): " + string.Join("/", Enumerable.Range(0, 9).Select(cost.Get)));
                int target = Enumerable.Range(2, 5).FirstOrDefault(m => cost.Get(m) > 0);
                ctx.Check("design.has-iron-need", target > 0, "the forging tab's current design needs at least one iron tier from Iron2 up", target > 0 ? "lowest tier " + target : "none");
                if (target == 0)
                {
                    yield break;
                }

                // Stock: everything at the design's need (so no spare Hardwood: the reserve is really needed), the target tier two short,
                // the tier below plentiful, charcoal max(5, need + 2): after the refine steps it is below the reserve of 5 unless the design alone needs 5 or more.
                var stock = new int[9];
                for (int m = 0; m < 9; m++)
                {
                    stock[m] = cost.Get(m);
                }

                stock[target] = Math.Max(0, cost.Get(target) - 2);
                stock[target - 1] = cost.Get(target - 1) + 143;
                stock[8] = Math.Max(Reserve, cost.Get(8) + 2);
                if (stock[7] < cost.Get(7))
                {
                    stock[7] = cost.Get(7);
                }

                for (int m = 0; m < 9; m++)
                {
                    if (stock[m] > 0)
                    {
                        fixture.Roster.AddToCounts(fixture.SmithingModel.GetCraftingMaterialItem((CraftingMaterials)m), stock[m]);
                    }
                }

                crafting.Vm.ExecuteSwitchToCrafting();
                yield return ScenarioStep.Ticks(3);

                var connector = new SmithingConnector();
                MaterialStock before = connector.GetMaterialStock();
                DesignRefinePlan plan = DesignRefinePlanner.Plan(connector.GetSmiths(), before, cost, Reserve);
                ctx.Check("design.plan-uses-reserve", plan.ReserveUsed > 0, "the setup needs reserve charcoal (no Hardwood, charcoal " + before.Get(8) + ", design needs " + cost.Get(8) + "), so the inquiry path is exercised",
                    "reserve use " + plan.ReserveUsed);
                ctx.Check("design.plan-complete", plan.IsComplete && plan.Actions.Count > 0, "the party can cover the missing materials by refining",
                    plan.IsComplete ? plan.Actions.Count + " steps, reserve use " + plan.ReserveUsed : "blocked: " + plan.Block + " " + plan.BlockMaterial + " " + plan.BlockCount);
                if (!plan.IsComplete)
                {
                    yield break;
                }

                // The line.
                Widget root = crafting.Root;
                Widget panel = root.FindChild(PanelId, true);
                Widget lineWidget = root.FindChild(TextId, true);
                Widget button = root.FindChild(ButtonId, true);
                bool visible = panel != null && panel.IsRecursivelyVisible() && lineWidget != null && button != null;
                ctx.Check("design.panel-visible", visible, "panel, line and button are in the live tree and visible",
                    panel == null ? "panel missing" : "visible " + panel.IsRecursivelyVisible() + ", line " + (lineWidget != null) + ", button " + (button != null));
                if (!visible)
                {
                    yield break;
                }

                // Expected independently of the planner: the setup made exactly the target tier min(2, need) short.
                int shortBy = Math.Min(2, cost.Get(target));
                string expected = "Missing for this design: " + shortBy + " " + fixture.SmithingModel.GetCraftingMaterialItem((CraftingMaterials)target).Name.ToString();
                bool listOk = plan.MissingList.Count == 1 && plan.MissingList[0].Key == target && plan.MissingList[0].Value == shortBy;
                ctx.Check("design.missing-list", listOk, "the plan's missing list is exactly " + shortBy + " of tier " + target,
                    string.Join(", ", plan.MissingList.Select(p => p.Value + " of " + p.Key)));
                string actual = ((TextWidget)lineWidget).Text;
                ctx.Check("design.line-text", actual == expected, "line reads '" + expected + "'", "'" + actual + "'");
                // The widget does not expose its measured text height, so this checks the field itself (in reference units): four lines of the 20 px brush.
                float fieldHeight = lineWidget.Size.Y / lineWidget.Context.CustomScale;
                ctx.Check("design.line-fits", fieldHeight >= 4 * 20f, "the text field holds four lines of the 20 px brush (reference units)", fieldHeight.ToString());
                ctx.Check("design.button-enabled", button.IsEnabled, "Refine missing is enabled", button.IsEnabled ? "enabled" : "disabled");

                foreach (string failure in Geometry(root, panel, lineWidget, button))
                {
                    ctx.Check("design.geometry", false, "line and button inside the panel, clear of material bar, smith card and overview button", failure);
                }

                ctx.Check("design.geometry-ok", !Geometry(root, panel, lineWidget, button).Any(), "no geometry violations", "checked");

                foreach (ScenarioStep step in ctx.Screenshot("design-missing-line"))
                {
                    yield return step;
                }

                // The click.
                ModLogTail logTail = ModLogTail.Begin();
                SmithingSession.Reset();
                shown = null;
                var mixin = ViewModelMixins.Get<DesignMissingMixin>(crafting.Vm);
                string hint = mixin == null ? null : mixin.RefineMissingHintText;
                string expectedHint = "Refines exactly what this design is missing, using your smiths' stamina. Uses " + plan.ReserveUsed + " of your " + Reserve + " reserve charcoal.";
                ctx.Check("design.hint-reserve", hint == expectedHint, "the tooltip reads '" + expectedHint + "'", "'" + hint + "'");
                var click = new ClickResult();
                foreach (ScenarioStep step in CraftingEntry.Press(root, ButtonId, true, click))
                {
                    yield return step;
                }

                ctx.Check("design.click", click.Clicked, "a real click on " + ButtonId, click.Note);
                yield return ScenarioStep.Ticks(2);

                bool expectInquiry = plan.ReserveUsed > 0;
                ctx.Check("design.reserve-inquiry", (shown != null) == expectInquiry,
                    expectInquiry ? "the plan uses " + plan.ReserveUsed + " reserve charcoal, so the inquiry is shown" : "no reserve use, so no inquiry",
                    shown == null ? "no inquiry" : "'" + shown.TitleText + "': " + shown.Text);
                if (shown != null)
                {
                    string expectedText = "Refining what this design is missing uses " + plan.ReserveUsed + " of your " + Reserve + " reserve charcoal (you have " + before.Get(8) + "). Continue?";
                    ctx.Check("design.inquiry-numbers", shown.Text == expectedText, "the inquiry reads '" + expectedText + "'", "'" + shown.Text + "'");
                    InformationManager.HideInquiry();
                    string failure = null;
                    try
                    {
                        shown.AffirmativeAction();
                    }
                    catch (Exception ex)
                    {
                        failure = ex.GetType().Name + ": " + ex.Message;
                    }

                    ctx.Check("design.yes-delegate-ran", failure == null, "the inquiry's Yes delegate ran without an exception", failure ?? "ok");
                }

                yield return ScenarioStep.Ticks(3);

                MaterialStock after = new SmithingConnector().GetMaterialStock();
                ctx.Log("stock after: " + string.Join("/", Enumerable.Range(0, 9).Select(after.Get)));
                var short9 = Enumerable.Range(0, 9).Where(m => after.Get(m) < cost.Get(m)).Select(m => MaterialNames.Name(m) + " " + after.Get(m) + "<" + cost.Get(m)).ToList();
                ctx.Check("design.covered", short9.Count == 0, "every material is at or above the design's need", short9.Count == 0 ? "covered" : string.Join(", ", short9));
                ctx.Check("design.main-action-enabled", crafting.Vm.IsMainActionEnabled, "vanilla's main action (craft) is enabled", crafting.Vm.IsMainActionEnabled.ToString());

                var expectedStock = before.Clone();
                foreach (RefineAction action in plan.Actions)
                {
                    SmithSnapshot smith = connector.GetSmiths().First(s => s.HeroId == action.HeroId);
                    expectedStock.Apply(smith.RefineFormulas[action.FormulaIndex]);
                }

                string diff = string.Join(", ", Enumerable.Range(0, 9).Where(m => expectedStock.Get(m) != after.Get(m)).Select(m => MaterialNames.Name(m) + " " + after.Get(m) + " vs " + expectedStock.Get(m)));
                ctx.Check("design.exactly-planned", diff.Length == 0, "the live stock equals the plan's simulated stock (nothing more refined)", diff.Length == 0 ? "equal" : diff);

                bool lineGone = !panel.IsRecursivelyVisible();
                ctx.Check("design.line-hidden-after", lineGone, "the line disappears once nothing is missing", lineGone ? "hidden" : "still visible: '" + ((TextWidget)lineWidget).Text + "'");

                // Proof lines.
                List<ProofLine> all = logTail.ProofLines();
                ProofLine ui = all.FirstOrDefault(l => l.Tag == "UI" && l.Has("button", "smithingsuite_refine_missing"));
                ctx.Check("design.proof-ui", ui != null && all.Count(l => l.Tag == "UI" && l.Has("button", "smithingsuite_refine_missing")) == 1,
                    "exactly one UI line button=smithingsuite_refine_missing", ModLogTail.Evidence(all.Where(l => l.Tag == "UI"), all.Count));
                ProofLine run = all.FirstOrDefault(l => l.Tag == "RUN" && l.Has("source", "design-missing"));
                ctx.Check("design.proof-run", run != null && run.Has("reserve", Reserve.ToString()), "RUN source=design-missing with reserve=" + Reserve,
                    ModLogTail.Evidence(all.Where(l => l.Tag == "RUN"), all.Count));
                List<ProofLine> refines = all.Where(l => l.Tag == "REFINE").ToList();
                int designRefines = refines.Count(l => l.Has("why", "design") && (l.Field("need") ?? string.Empty).StartsWith(MaterialNames.Name(target) + ":"));
                ctx.Check("design.proof-refine", designRefines > 0 && designRefines == refines.Count, "every REFINE line says 'why=design need=" + MaterialNames.Name(target) + ":n'",
                    ModLogTail.Evidence(refines, all.Count));
                ProofLine end = all.FirstOrDefault(l => l.Tag == "RUN-END");
                ctx.Check("design.proof-run-end", end != null && end.Has("refused", "0") && end.Has("refined", plan.Actions.Count.ToString()),
                    "RUN-END with refined=" + plan.Actions.Count + " refused=0", end == null ? "no RUN-END line" : end.Raw);
            }
            finally
            {
                InformationManager.OnShowInquiry -= capture;
                InformationManager.HideInquiry();
                for (int pops = 0; pops < 5 && Game.Current.GameStateManager.ActiveState is CraftingState; pops++)
                {
                    Game.Current.GameStateManager.PopState();
                }

                if (changedSettings)
                {
                    SmeltScenarioSupport.RestoreStep(ctx, "design-mcm", () =>
                    {
                        SmithingSuiteConfig.CharcoalReserve = reserveBefore;
                        SmithingSuiteMcmSettings.Apply();
                    });
                }

                SmithingSession.Reset();
                fixture.Restore(ctx);
                TownFixture.LeaveTownNow();
            }
        }

        // Rect checks of D7: everything stays inside its panel, the panel inside the screen and clear of the vanilla material bar, the smith card and our overview button.
        private static List<string> Geometry(Widget root, Widget panel, Widget line, Widget button)
        {
            var problems = new List<string>();
            float pl, pt, pr, pb;
            CraftingEntry.Rect(panel, out pl, out pt, out pr, out pb);
            Check(problems, "panel inside the screen", root, panel);
            Check(problems, "panel inside its parent", panel.ParentWidget, panel);
            Check(problems, "line inside the panel", panel, line);
            Check(problems, "button inside the panel", panel, button);

            float ll, lt, lr, lb, bl, bt, br, bb;
            CraftingEntry.Rect(line, out ll, out lt, out lr, out lb);
            CraftingEntry.Rect(button, out bl, out bt, out br, out bb);
            if (Math.Min(lr, br) - Math.Max(ll, bl) > 1f && Math.Min(lb, bb) - Math.Max(lt, bt) > 1f)
            {
                problems.Add("line and button overlap");
            }

            foreach (Widget w in root.GetAllChildrenRecursive())
            {
                string type = w.GetType().Name;
                bool bar = type == "CraftingMaterialVisualBrushWidget" || type == "ChangeAmountTextWidget";
                bool other = w.Id == "CharacterSelection" || w.Id == "SmithingSuiteOverviewButtonWrapper";
                if (!(bar || other) || !w.IsRecursivelyVisible() || w.Size.X <= 0 || w.Size.Y <= 0)
                {
                    continue;
                }

                if (bar && type == "ChangeAmountTextWidget" && w.Size.X < 1f)
                {
                    continue;
                }

                float l, t, r, b;
                CraftingEntry.Rect(w, out l, out t, out r, out b);
                if (Math.Min(r, pr) - Math.Max(l, pl) > 1f && Math.Min(b, pb) - Math.Max(t, pt) > 1f)
                {
                    problems.Add("panel [" + (int)pl + "," + (int)pt + "," + (int)pr + "," + (int)pb + "] overlaps " + (string.IsNullOrEmpty(w.Id) ? type : w.Id) + " [" + (int)l + "," + (int)t + "," + (int)r + "," + (int)b + "]");
                }
            }

            return problems;
        }

        private static void Check(List<string> problems, string what, Widget outer, Widget inner)
        {
            float ol, ot, orr, ob, il, it, ir, ib;
            CraftingEntry.Rect(outer, out ol, out ot, out orr, out ob);
            CraftingEntry.Rect(inner, out il, out it, out ir, out ib);
            if (il < ol - 1f || it < ot - 1f || ir > orr + 1f || ib > ob + 1f)
            {
                problems.Add(what + " violated: inner [" + (int)il + "," + (int)it + "," + (int)ir + "," + (int)ib + "] outer [" + (int)ol + "," + (int)ot + "," + (int)orr + "," + (int)ob + "]");
            }
        }
    }
}
