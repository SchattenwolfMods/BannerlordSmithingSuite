using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.Encounters;
using TaleWorlds.CampaignSystem.GameMenus;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.Core;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// SM-20 (Slice 20): smithing while waiting, in game. In a peaceful town the roster holds only iron ore, Hardwood and
    /// charcoal and the main hero (the only smith) is at max stamina. With "Smith While Waiting" on, Also Smelt off, keep
    /// stamina 0 and an Iron Ore reserve of 5, the REAL wait state is entered like vanilla's "Wait here for some time"
    /// option does: <c>GameMenu.SwitchToMenu("town_wait_menus")</c> (PlayerTownVisitCampaignBehavior). Its on-init sets
    /// <c>PlayerEncounter.Current.IsPlayerWaiting = true</c> and SwitchToMenu starts the wait (<c>IsWaitActive</c>), so
    /// WaitSmithingBehavior's gate sees exactly what it sees in play. Game time then runs with <c>Days(1)</c> (at least 3
    /// hourly ticks are collected), and the wait ends through the real "wait_leave" option (RunMenuOptionConsequence, which
    /// fires GameMenuOptionSelectedEvent, i.e. the behavior's EndWait).
    /// Phase 1 (on): WAIT lines with refined &gt; 0 and stamina a &gt; b, real stamina down and iron bars up, ore never below
    /// the reserve, no per-action REFINE/SMELT/RUN/RUN-END line (silent trace), one WAIT-END with ticks = number of WAIT
    /// lines and refined = their sum. Phase 2 (negative control): the same wait with the setting off, ore topped up again;
    /// no WAIT/WAIT-END line, stock and stamina unchanged. Settings, roster and stamina are restored.
    /// </summary>
    /// <remarks>
    /// Stamina starts at max (not a mid value) on purpose: vanilla recovers stamina in a settlement every hour, which
    /// would blur "stamina went down" and "stamina unchanged"; at max it can only fall by the smiths' work and cannot rise.
    /// The green summary message (InformationManager) is not readable by the rig, so it is not checked here; the WAIT-END
    /// numbers carry the same figures. The wait menu can be left by a vanilla interrupt (e.g. a map event) during Days(1);
    /// then the setup check after the wait fails instead of hiding it.
    /// </remarks>
    public sealed class WaitSmithingScenario : IScenario
    {
        private const string WaitMenuId = "town_wait_menus";
        private const string LeaveOptionId = "wait_leave";
        private const int OreReserve = 5;
        private const int StartOre = 30;
        private const int StartWood = 30;
        private const int StartCharcoal = 30;
        private const int MinHours = 3;
        private const int MaxDayWaits = 3;

        public string Id => "smithing.wait-smithing";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            var hours = new HourCounter();
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                SmithingSuiteMcmSettings settings = fixture.Settings;
                settings.WaitSmithingEnabled = true;
                settings.WaitSmithingAlsoSmelt = false;
                settings.WaitSmithingKeepStamina = 0;
                settings.OreReserve = OreReserve;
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

                SetStock(fixture, StartOre, StartWood, StartCharcoal);
                int startStamina = fixture.Crafting.GetHeroCraftingStamina(fixture.Hero);
                int maxStamina = fixture.Crafting.GetMaxHeroCraftingStamina(fixture.Hero);
                ctx.Check("wait.setup-stamina", startStamina == maxStamina && startStamina > 0, "main hero at max stamina (> 0)",
                    startStamina + "/" + maxStamina);
                yield return ScenarioStep.Ticks(1);

                var connector = new SmithingConnector();
                MaterialStock before = connector.GetMaterialStock();
                bool stockOk = before.Get(0) == StartOre && before.Get(7) == StartWood && before.Get(8) == StartCharcoal;
                ctx.Check("wait.setup-stock", stockOk, "party stock Ore/Hardwood/Charcoal " + StartOre + "/" + StartWood + "/" + StartCharcoal,
                    before.Get(0) + "/" + before.Get(7) + "/" + before.Get(8));
                if (!stockOk || startStamina != maxStamina)
                {
                    yield break;
                }

                // ---- Phase 1: wait with the feature on.
                ModLogTail log1 = ModLogTail.Begin();
                string enter1 = EnterWait();
                yield return ScenarioStep.Ticks(1);
                bool waiting1 = IsRealWait(out string state1);
                ctx.Check("wait.enter", enter1 == null && waiting1, "menu '" + WaitMenuId + "' is active, IsWaitActive and IsPlayerWaiting",
                    enter1 ?? state1);
                if (!waiting1)
                {
                    yield break;
                }

                hours.Count = 0;
                CampaignEvents.HourlyTickEvent.AddNonSerializedListener(hours, hours.OnHourlyTick);
                for (int days = 0; days < MaxDayWaits && hours.Count < MinHours; days++)
                {
                    yield return ScenarioStep.Days(1);
                }

                CampaignEvents.HourlyTickEvent.ClearListeners(hours);
                ctx.Log("hourly ticks while waiting: " + hours.Count);
                ctx.Check("wait.hours", hours.Count >= MinHours, ">= " + MinHours + " hourly ticks passed", hours.Count.ToString());

                bool stillWaiting = IsRealWait(out string stateEnd);
                ctx.Check("wait.still-waiting", stillWaiting, "still in the wait state before wait_leave (no vanilla interrupt)", stateEnd);

                MaterialStock after = connector.GetMaterialStock();
                int staminaAfter = fixture.Crafting.GetHeroCraftingStamina(fixture.Hero);
                int barsBefore = Bars(before);
                int barsAfter = Bars(after);

                // End the wait through the real option, so the behavior's EndWait runs as in play.
                string leave = LeaveWait();
                ctx.Check("wait.leave", leave == null, "option '" + LeaveOptionId + "' found and run", leave ?? "ok");
                List<ProofLine> proof1 = log1.ProofLines();

                List<ProofLine> waits = proof1.Where(l => l.Tag == "WAIT").ToList();
                int sumRefined = waits.Sum(l => Int(l.Field("refined")));
                bool staminaDown = waits.Count > 0 && waits.All(l => Pair(l.Field("stamina"), out int a, out int b) && a > b);
                ctx.Check("wait.proof-wait-lines", waits.Count >= 1 && sumRefined > 0 && staminaDown,
                    ">= 1 WAIT line, refined > 0, stamina a > b on every line",
                    waits.Count + " WAIT lines, refined " + sumRefined + " | " + ModLogTail.Evidence(waits, proof1.Count));

                ctx.Check("wait.live-stamina", staminaAfter < startStamina, "smith stamina below the start " + startStamina,
                    startStamina + " -> " + staminaAfter);
                ctx.Check("wait.live-bars", barsAfter > barsBefore, "iron bars (Iron1..Iron6) above the start " + barsBefore, barsBefore + " -> " + barsAfter);
                ctx.Check("wait.ore-reserve", after.Get(0) >= OreReserve, "iron ore >= reserve " + OreReserve + " (started at " + StartOre + ")",
                    before.Get(0) + " -> " + after.Get(0));

                string[] perAction = { "REFINE", "SMELT", "RUN", "RUN-END", "BULK", "HOLD" };
                List<ProofLine> loud = proof1.Where(l => perAction.Contains(l.Tag)).ToList();
                ctx.Check("wait.silent-trace", loud.Count == 0, "no " + string.Join("/", perAction) + " line during the wait",
                    loud.Count == 0 ? "none (" + proof1.Count + " proof lines appended)" : ModLogTail.Evidence(loud, proof1.Count));

                List<ProofLine> ends = proof1.Where(l => l.Tag == "WAIT-END").ToList();
                ProofLine end = ends.FirstOrDefault();
                bool endOk = ends.Count == 1 && Int(end.Field("ticks")) == waits.Count && Int(end.Field("refined")) == sumRefined;
                ctx.Check("wait.proof-wait-end", endOk, "one WAIT-END with ticks=" + waits.Count + " refined=" + sumRefined,
                    ends.Count + " WAIT-END | " + ModLogTail.Evidence(ends, proof1.Count));

                // ---- Phase 2: negative control, feature off, same wait.
                fixture.RefillStamina();
                SetStock(fixture, StartOre, StartWood, StartCharcoal);
                settings.WaitSmithingEnabled = false;
                SmithingSuiteMcmSettings.Apply();
                yield return ScenarioStep.Ticks(1);

                MaterialStock off0 = connector.GetMaterialStock();
                int staminaOff0 = fixture.Crafting.GetHeroCraftingStamina(fixture.Hero);
                ModLogTail log2 = ModLogTail.Begin();
                string enter2 = EnterWait();
                yield return ScenarioStep.Ticks(1);
                bool waiting2 = IsRealWait(out string state2);
                ctx.Check("wait.off-enter", enter2 == null && waiting2, "wait state active again (feature off)", enter2 ?? state2);
                if (!waiting2)
                {
                    yield break;
                }

                hours.Count = 0;
                CampaignEvents.HourlyTickEvent.AddNonSerializedListener(hours, hours.OnHourlyTick);
                yield return ScenarioStep.Days(1);
                CampaignEvents.HourlyTickEvent.ClearListeners(hours);
                ctx.Check("wait.off-hours", hours.Count >= 1, ">= 1 hourly tick while waiting with the feature off", hours.Count.ToString());

                MaterialStock off1 = connector.GetMaterialStock();
                int staminaOff1 = fixture.Crafting.GetHeroCraftingStamina(fixture.Hero);
                string leave2 = LeaveWait();
                ctx.Check("wait.off-leave", leave2 == null, "option '" + LeaveOptionId + "' found and run", leave2 ?? "ok");

                List<ProofLine> proof2 = log2.ProofLines();
                List<ProofLine> waitLines2 = proof2.Where(l => l.Tag == "WAIT" || l.Tag == "WAIT-END").ToList();
                ctx.Check("wait.off-no-wait-line", waitLines2.Count == 0, "no WAIT / WAIT-END line with the feature off",
                    waitLines2.Count == 0 ? "none (" + proof2.Count + " proof lines appended)" : ModLogTail.Evidence(waitLines2, proof2.Count));
                string stockDiff = string.Join(",", Enumerable.Range(0, 9).Where(m => off0.Get(m) != off1.Get(m)).Select(m => m + ":" + off0.Get(m) + "->" + off1.Get(m)));
                ctx.Check("wait.off-stock-unchanged", stockDiff.Length == 0, "all 9 materials unchanged", stockDiff.Length == 0 ? "equal" : stockDiff);
                ctx.Check("wait.off-stamina-unchanged", staminaOff1 == staminaOff0, "stamina unchanged at " + staminaOff0, staminaOff0 + " -> " + staminaOff1);
            }
            finally
            {
                // Idempotent: nothing happens for an owner that is not registered.
                CampaignEvents.HourlyTickEvent.ClearListeners(hours);
                // Restores roster, stamina of every smith and the MCM values (incl. wait settings and OreReserve through the pin).
                fixture.Restore(ctx);
                SmithingSession.Reset();
                TownFixture.LeaveTownNow();
            }
        }

        // Replaces the party's ore/wood/charcoal by exactly the given counts (nothing else of the stash is touched).
        private static void SetStock(OverviewFixture fixture, int ore, int wood, int charcoal)
        {
            int[] target = new int[9];
            target[0] = ore;
            target[7] = wood;
            target[8] = charcoal;
            MaterialStock now = new SmithingConnector().GetMaterialStock();
            foreach (int material in new[] { 0, 7, 8 })
            {
                int delta = target[material] - now.Get(material);
                if (delta != 0)
                {
                    fixture.Roster.AddToCounts(fixture.SmithingModel.GetCraftingMaterialItem((CraftingMaterials)material), delta);
                }
            }
        }

        // Same call as the town option "Wait here for some time" (PlayerTownVisitCampaignBehavior): returns null or a failure text.
        private static string EnterWait()
        {
            if (!TownFixture.IsInTownMenu())
            {
                return "not on menu 'town' (" + (Campaign.Current.CurrentMenuContext?.GameMenu?.StringId ?? "no menu") + ")";
            }

            GameMenu.SwitchToMenu(WaitMenuId);
            return null;
        }

        private static bool IsRealWait(out string state)
        {
            GameMenu menu = Campaign.Current.CurrentMenuContext?.GameMenu;
            PlayerEncounter encounter = PlayerEncounter.Current;
            bool menuOk = menu != null && menu.StringId == WaitMenuId && menu.IsWaitActive;
            bool waiting = encounter != null && encounter.IsPlayerWaiting;
            state = "menu " + (menu?.StringId ?? "none") + ", IsWaitActive " + (menu != null && menu.IsWaitActive)
                + ", IsPlayerWaiting " + waiting;
            return menuOk && waiting;
        }

        // The real "Stop waiting" option; RunMenuOptionConsequence also dispatches GameMenuOptionSelectedEvent.
        private static string LeaveWait()
        {
            var context = Campaign.Current.CurrentMenuContext;
            GameMenu menu = context?.GameMenu;
            if (menu == null)
            {
                return "no current menu";
            }

            for (int i = 0; i < menu.MenuItemAmount; i++)
            {
                if (menu.GetMenuOptionIdString(i) == LeaveOptionId)
                {
                    menu.RunMenuOptionConsequence(context, i);
                    return null;
                }
            }

            return "option '" + LeaveOptionId + "' missing on menu " + menu.StringId;
        }

        private static int Bars(MaterialStock stock)
        {
            return Enumerable.Range(1, 6).Sum(stock.Get);
        }

        private static int Int(string value)
        {
            int parsed;
            return int.TryParse(value, out parsed) ? parsed : 0;
        }

        // "80->20" into 80 and 20.
        private static bool Pair(string text, out int a, out int b)
        {
            a = 0;
            b = 0;
            string[] parts = (text ?? string.Empty).Split(new[] { "->" }, System.StringSplitOptions.None);
            return parts.Length == 2 && int.TryParse(parts[0], out a) && int.TryParse(parts[1], out b);
        }

        private sealed class HourCounter
        {
            public int Count { get; set; }

            public void OnHourlyTick()
            {
                Count++;
            }
        }
    }
}
