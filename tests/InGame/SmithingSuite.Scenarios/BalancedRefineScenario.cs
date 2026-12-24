using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using SmithingSuite.UI.Overview;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.GameState;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TaleWorlds.ScreenSystem;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-15 (SPEC-SLICE15 AC6): balanced refining and the charcoal reserve, in game. The roster is
    /// emptied of smithing inputs and set to the stock of the proof-log bug report (Ore 138, Iron1 145,
    /// Iron4 2, Iron5 38, Wood 15, Charcoal 0, no smeltable weapons), the settings to Balanced / 10 / 5, and
    /// the town option "smithingsuite_auto" is clicked once. Afterwards the party has charcoal at or above
    /// the reserve, Iron2 raised, Iron5 and Iron6 untouched (the old plan turned that stock into Iron6),
    /// the live stock equals the preview's simulated one, the planned charcoal balance never dipped below the
    /// reserve at any step of the run, and the proof log holds the RUN line with goal, target and reserve and
    /// REFINE lines with their why. After the run the smithy overview window is opened and the ONE
    /// screenshot (balanced-refine-after) is taken of it.
    /// </summary>
    /// <remarks>
    /// Own rig suite (the SM suite is at the 20-screenshot cap). The rig bug that makes the first shot of a
    /// run show the loading screen is not worked around here, to keep to the one shot; the window is opened
    /// well after the town was entered, so it should not hit it. Settings and roster are restored.
    ///
    /// Why the checks are what they are: the hero's charcoal formula yields 1 (or 3 with CharcoalMaker). With
    /// yield 1, 15 Hardwood make 7 charcoal (Slice 19: 12 of them with the Hardwood reserve of 3, so a little less):
    /// 5 stay as the reserve, so the run can only start on Iron2 (curve target 7; Iron3 would be 5) and Iron3 is NOT reachable; with yield 3 it makes 21 and could reach a few Iron3 but
    /// still never Iron4 or higher. So Iron5/Iron6 unchanged is safe either way, while Iron3 is deliberately
    /// not asserted.
    /// </remarks>
    public sealed class BalancedRefineScenario : IScenario
    {
        private const string AutoOptionId = "smithingsuite_auto";
        private const int Target = 10;
        private const int Reserve = 5;
        private const int Curve = 70;          // Slice 19: Iron2 target = round(10 x 0.7) = 7
        private const int Iron2Target = 7;
        private const int WoodReserve = 3;     // of the 15 Hardwood, 3 must stay (12 make the charcoal)

        private static readonly int[] StartStock = { 138, 145, 0, 0, 2, 38, 0, 15, 0 };

        public string Id => "smithing.balanced-refine";

        // Replays the planned refine actions on the starting stock in execution order (smelt-phase charcoal, refines, rest-phase
        // charcoal; this scenario has no smelts) and returns the first step that leaves charcoal below min(what it was, reserve).
        private static string CharcoalDip(RunPreview preview, int startCharcoal)
        {
            MaterialStock stock = preview.Before.Stock.Clone();
            var actions = preview.Smelt.CharcoalActions.Concat(preview.Refine.Actions).Concat(preview.Rest.CharcoalActions).ToList();
            for (int i = 0; i < actions.Count; i++)
            {
                SmithSnapshot smith = preview.Before.Smiths.First(x => x.HeroId == actions[i].HeroId);
                int was = stock.Get(8);
                stock.Apply(smith.RefineFormulas[actions[i].FormulaIndex]);
                if (stock.Get(8) < System.Math.Min(was, Reserve))
                {
                    return "step " + i + ": charcoal " + was + " -> " + stock.Get(8);
                }
            }

            return null;
        }

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            SmithingSuiteMcmSettings settings = null;
            bool balancedBefore = true;
            int targetBefore = 0;
            int reserveBefore = 0;
            int curveBefore = 100;
            int woodReserveBefore = 0;
            bool changedSettings = false;
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                settings = fixture.Settings;
                balancedBefore = SmithingSuiteConfig.RefineBalanced;
                targetBefore = SmithingSuiteConfig.TargetBarsPerTier;
                reserveBefore = SmithingSuiteConfig.CharcoalReserve;
                curveBefore = SmithingSuiteConfig.TierCurvePercent;
                woodReserveBefore = SmithingSuiteConfig.HardwoodReserve;
                changedSettings = true;
                SmithingSuiteConfig.RefineBalanced = true;
                SmithingSuiteConfig.TargetBarsPerTier = Target;
                SmithingSuiteConfig.CharcoalReserve = Reserve;
                SmithingSuiteConfig.TierCurvePercent = Curve;
                SmithingSuiteConfig.HardwoodReserve = WoodReserve;
                SmithingSuiteMcmSettings.Apply();

                Settlement town = TownFixture.FindTown(TownFixture.IsAtPeaceWithPlayer);
                if (town == null)
                {
                    throw new System.InvalidOperationException("no town that is not besieged, has no map event and is not at war with the player");
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                for (int material = 0; material < StartStock.Length; material++)
                {
                    if (StartStock[material] > 0)
                    {
                        fixture.Roster.AddToCounts(fixture.SmithingModel.GetCraftingMaterialItem((CraftingMaterials)material), StartStock[material]);
                    }
                }

                yield return ScenarioStep.Ticks(1);

                var connector = new SmithingConnector();
                MaterialStock before = connector.GetMaterialStock();
                bool stockOk = Enumerable.Range(0, StartStock.Length).All(m => before.Get(m) == StartStock[m]);
                ctx.Check("balanced.setup-stock", stockOk, "party stock is " + string.Join("/", StartStock) + " (Ore..Charcoal)",
                    string.Join("/", Enumerable.Range(0, StartStock.Length).Select(before.Get)));
                if (!stockOk)
                {
                    yield break;
                }

                // What the click must do: the plan made now, on the state the click will read.
                RunPreview preview = OverviewStaleScenario.Preview(connector);
                ctx.Check("balanced.preview", preview.Refine.Actions.Count > 0, "the preview plans refines",
                    preview.Refine.Actions.Count + " refines planned");
                ctx.Check("balanced.preview-policy", preview.Options.Refine.Goal == RefineGoal.Balanced
                        && preview.Options.Refine.TargetPerTier == Target && preview.Options.Refine.CharcoalReserve == Reserve
                        && preview.Options.Refine.TierCurvePercent == Curve && preview.Options.Refine.HardwoodReserve == WoodReserve,
                    "run options carry Balanced / " + Target + " / " + Reserve + " / curve " + Curve + " / Hardwood reserve " + WoodReserve,
                    preview.Options.Refine.Goal + " / " + preview.Options.Refine.TargetPerTier + " / " + preview.Options.Refine.CharcoalReserve
                        + " / curve " + preview.Options.Refine.TierCurvePercent + " / Hardwood reserve " + preview.Options.Refine.HardwoodReserve);
                if (preview.Refine.Actions.Count == 0)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(5);
                var context = Campaign.Current.CurrentMenuContext;
                GameMenu menu = context == null ? null : context.GameMenu;
                bool inTown = menu != null && menu.StringId == "town";
                ctx.Check("balanced.town-menu", inTown, "current menu is 'town'", menu == null ? "no menu" : menu.StringId);
                if (!inTown)
                {
                    yield break;
                }

                int index = -1;
                for (int i = 0; i < menu.MenuItemAmount; i++)
                {
                    if (menu.GetMenuOptionIdString(i) == AutoOptionId)
                    {
                        index = i;
                        break;
                    }
                }

                bool usable = index >= 0 && menu.GetMenuOptionConditionsHold(Game.Current, context, index) && menu.GetGameMenuOption(index).IsEnabled;
                ctx.Check("balanced.option", usable, "town option '" + AutoOptionId + "' is present and enabled", index >= 0 ? "index " + index : "missing");
                if (!usable)
                {
                    yield break;
                }

                ModLogTail logTail = ModLogTail.Begin();
                menu.RunMenuOptionConsequence(context, index);
                yield return ScenarioStep.Ticks(2);

                MaterialStock after = new SmithingConnector().GetMaterialStock();
                ctx.Log("stock after: " + string.Join("/", Enumerable.Range(0, StartStock.Length).Select(after.Get)));

                // AC1 in game: the low tiers are raised, the high tiers left alone, the reserve kept.
                ctx.Check("balanced.iron2-raised", after.Get(2) > before.Get(2), "Iron2 rose above " + before.Get(2),
                    before.Get(2) + " -> " + after.Get(2));
                ctx.Check("balanced.high-tiers-untouched", after.Get(5) == before.Get(5) && after.Get(6) == before.Get(6),
                    "Iron5 " + before.Get(5) + " and Iron6 " + before.Get(6) + " unchanged (the old plan made Iron6 first)",
                    "Iron5 " + after.Get(5) + ", Iron6 " + after.Get(6));
                // AC2 in game: 15 wood is enough for the reserve (at least 7 charcoal), and nothing took it below.
                ctx.Check("balanced.reserve-kept", after.Get(8) >= Reserve, "charcoal >= " + Reserve, after.Get(8).ToString());
                // Slice 19: the Hardwood reserve holds (charcoal was made from the other 12 only).
                ctx.Check("balanced.hardwood-reserve-kept", after.Get(7) >= WoodReserve, "Hardwood >= " + WoodReserve, after.Get(7).ToString());

                List<string> diffs = OverviewStaleScenario.StockDiffs(preview);
                ctx.Check("balanced.stock-as-predicted", diffs.Count == 0, "the live 9-material stock equals the preview's simulated stock",
                    diffs.Count == 0 ? "equal" : string.Join("; ", diffs));

                // AC4: the lines this click wrote.
                List<ProofLine> all = logTail.ProofLines();
                ProofLine run = all.FirstOrDefault(l => l.Tag == "RUN" && l.Has("source", "menu-auto"));
                ctx.Check("balanced.proof-run", run != null && run.Has("goal", "balanced") && run.Has("target", Target.ToString()) && run.Has("reserve", Reserve.ToString())
                        && run.Has("curve", Curve.ToString()) && run.Has("woodres", WoodReserve.ToString()) && run.Has("targets", "10/7/5/3/2/2"),
                    "RUN line with goal=balanced target=" + Target + " reserve=" + Reserve + " curve=" + Curve + " woodres=" + WoodReserve + " targets=10/7/5/3/2/2", ModLogTail.Evidence(all.Where(l => l.Tag == "RUN"), all.Count));
                List<ProofLine> refines = all.Where(l => l.Tag == "REFINE").ToList();
                ProofLine fill = refines.FirstOrDefault(l => l.Has("why", "fill") && l.Has("tier", "Iron2") && l.Has("target", Iron2Target.ToString()));
                ctx.Check("balanced.proof-fill", fill != null, "a REFINE line 'why=fill tier=Iron2 ... target=" + Iron2Target + "' (the curve target)",
                    ModLogTail.Evidence(refines, all.Count));
                ProofLine charcoal = refines.FirstOrDefault(l => l.Has("why", "charcoal") && l.Has("reserve", Reserve.ToString()));
                ctx.Check("balanced.proof-charcoal", charcoal != null, "a REFINE line 'why=charcoal reserve=" + Reserve + "'",
                    ModLogTail.Evidence(refines.Where(l => l.Field("why") != "fill"), all.Count));
                ProofLine end = all.FirstOrDefault(l => l.Tag == "RUN-END");
                ctx.Check("balanced.proof-run-end", end != null && end.Has("refused", "0"), "a RUN-END line with refused=0",
                    end == null ? "no RUN-END line" : end.Raw);

                // AC2 mid-run: with nothing refused the run did exactly what the preview planned, so the charcoal
                // balance of the planned steps, in replay order, is the live one. It never goes below the reserve.
                string dip = CharcoalDip(preview, before.Get(8));
                ctx.Check("balanced.reserve-never-undercut", dip == null, "charcoal never below min(start, " + Reserve + ") at any planned step",
                    dip ?? "held over " + (preview.Smelt.CharcoalActions.Count + preview.Refine.Actions.Count + preview.Rest.CharcoalActions.Count) + " refine steps");

                // The smithy overview after the run, and the one screenshot.
                var holder = new OverviewWindowScenario.ScreenRef();
                foreach (ScenarioStep step in OverviewWindowScenario.OpenOverviewByClick(ctx, "balanced.window", holder))
                {
                    yield return step;
                }

                bool up = holder.Screen != null;
                ctx.Check("balanced.window-up", up, "the Smithy overview is on top after the run", up ? "ok" : "not up, top screen: " + (ScreenManager.TopScreen?.GetType().Name ?? "null"));
                if (up)
                {
                    yield return ScenarioStep.Ticks(2);
                    foreach (ScenarioStep step in ctx.Screenshot("balanced-refine-after"))
                    {
                        yield return step;
                    }

                    foreach (ScenarioStep step in OverviewWindowScenario.CloseByClick(ctx, "balanced.close", holder.Screen, false))
                    {
                        yield return step;
                    }

                    yield return ScenarioStep.Ticks(2);
                }
            }
            finally
            {
                // Pop synchronously so no layer outlives the scenario (capped: a pop that does nothing must not hang the rig).
                for (int pops = 0; pops < 5 && ScreenManager.TopScreen is SmithyOverviewScreen; pops++)
                {
                    ScreenManager.PopScreen();
                }

                InformationManager.HideInquiry();
                for (int pops = 0; pops < 5 && Game.Current.GameStateManager.ActiveState is CraftingState; pops++)
                {
                    Game.Current.GameStateManager.PopState();
                }

                if (changedSettings)
                {
                    SmeltScenarioSupport.RestoreStep(ctx, "balanced-mcm", () =>
                    {
                        SmithingSuiteConfig.RefineBalanced = balancedBefore;
                        SmithingSuiteConfig.TargetBarsPerTier = targetBefore;
                        SmithingSuiteConfig.CharcoalReserve = reserveBefore;
                        SmithingSuiteConfig.TierCurvePercent = curveBefore;
                        SmithingSuiteConfig.HardwoodReserve = woodReserveBefore;
                        SmithingSuiteMcmSettings.Apply();
                    });
                }

                SmithingSession.Reset();
                fixture.Restore(ctx);
                TownFixture.LeaveTownNow();
            }
        }
    }
}
