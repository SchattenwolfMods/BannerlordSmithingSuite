using System;
using System.Collections.Generic;
using System.Linq;
using SmithingSuite.Integration;
using SmithingSuite.Logic;
using TaleWorlds.CampaignSystem;
using TaleWorlds.CampaignSystem.ComponentInterfaces;
using TaleWorlds.CampaignSystem.Settlements;
using TaleWorlds.CampaignSystem.ViewModelCollection.WeaponCrafting.Smelting;
using TaleWorlds.Core;
using TaleWorlds.Library;
using TestRig.Harness.Fixtures;
using TestRig.Harness.Logic;

namespace SmithingSuite.Scenarios
{
    /// <summary>
    /// Slice 16 (SPEC-SLICE16-BULK-INPUT.md AC2/AC4), smelt part: a click on the vanilla <c>MainActionButtonWidget</c> on the
    /// Smelt tab: a plain click smelts exactly one piece; in a fresh session the first Shift click shows the confirmation (exact
    /// text with count and item name) and smelts nothing; No leaves the session flag unset; Ctrl asks again and, with Yes invoked,
    /// smelts the unlocked stack of the selected kind and leaves a locked stack of the same item and another kind alone. A later
    /// Shift click smelts exactly 5 without asking again; with the locked stack selected it does nothing. Protection without a lock:
    /// an unlocked stack of the same item (with a better modifier) left out in the Smithy overview is never taken (also not when it is selected: Shift only says "nothing to
    /// smelt"), Ctrl leaves it alone when vanilla's selection jumps to it after the last normal piece, and a normal stack at Max
    /// Smelt Value survives Ctrl. The modifier state is set through
    /// <c>ModifierKeys.Override</c>. Setup: every smithing input stashed, an ordinary weapon as an unlocked stack, a locked Fine
    /// stack of it (inventory lock, set before the screen opens), a left-out stack with a better modifier and a second weapon kind, plus charcoal; the main hero as the only
    /// smith at full stamina; roster, locks, stamina and the once-per-session flag are restored. One screenshot: right after the
    /// click (the harness closes active inquiries on its own, so the captured InquiryData is the proof it was shown). Not part
    /// of any rig suite list.
    /// </summary>
    public sealed class BulkSmeltScenario : IScenario
    {
        private const int PlainCount = 3;
        // Distinct from the plain stack's remaining count (2), so "<n>x " in the text can only come from the locked stack.
        private const int LockedCount = 4;
        private const int OtherCount = 2;
        private const int ShiftStock = 7;
        private const int UnlockedFineCount = 6;
        private const int CharcoalCount = 20;
        private const int ReserveSetting = 5;

        public string Id => "smithing.bulk-smelt";

        public IEnumerable<ScenarioStep> Run(IScenarioContext ctx)
        {
            var fixture = new OverviewFixture();
            IViewDataTracker viewData = Campaign.Current == null ? null : Campaign.Current.GetCampaignBehavior<IViewDataTracker>();
            List<string> locksBefore = viewData == null ? null : viewData.GetInventoryLocks().ToList();
            bool confirmedBefore = SmithingSession.BulkSmeltConfirmed;
            string leftOutKey = null;
            try
            {
                if (!fixture.Begin(ctx))
                {
                    yield break;
                }

                ItemObject weapon = fixture.Weapon;
                ItemModifier fine = SmeltScenarioSupport.FindFineModifier();
                SmithingModel model = fixture.SmithingModel;
                ItemObject other = SmeltScenarioSupport.FindOrdinaryWeapons(model, (item, output) => item != weapon).FirstOrDefault();
                ItemModifier better = SmeltScenarioSupport.FindOtherFineOrBetterModifier(fine);
                ctx.Check("setup.fine", fine != null, "a Fine item modifier exists", fine == null ? "none" : fine.StringId);
                ctx.Check("setup.better", better != null, "a second Fine-or-better item modifier exists", better == null ? "none" : better.StringId);
                ctx.Check("setup.other", other != null, "a second ordinary weapon kind exists", other == null ? "none" : other.StringId);
                ctx.Check("setup.view-data", viewData != null, "IViewDataTracker registered", viewData != null ? "ok" : "null");
                if (fine == null || better == null || other == null || viewData == null)
                {
                    yield break;
                }

                SmithingSession.BulkSmeltConfirmed = false;
                ModLogTail logTail = ModLogTail.Begin();

                Settlement town = TownFixture.FindTown(TownFixture.IsAtPeaceWithPlayer);
                if (town == null)
                {
                    throw new InvalidOperationException("no town that is not besieged, has no map event and is not at war with the player");
                }

                foreach (ScenarioStep step in TownFixture.EnterTown(town))
                {
                    yield return step;
                }

                // Stock and lock BEFORE the crafting screen opens: vanilla's SmeltingVM copies the lock list when it is built.
                fixture.Roster.AddToCounts(weapon, PlainCount);
                fixture.Roster.AddToCounts(new EquipmentElement(weapon, fine), LockedCount);
                fixture.Roster.AddToCounts(new EquipmentElement(weapon, better), UnlockedFineCount);
                fixture.Roster.AddToCounts(other, OtherCount);
                fixture.Roster.AddToCounts(DefaultItems.Charcoal, CharcoalCount);
                viewData.SetInventoryLocks(locksBefore.Concat(new[] { SmeltScenarioSupport.LockKey(weapon, fine) }).ToList());
                // Quality protects nothing; this stack is kept because the player unticked it in the overview.
                leftOutKey = SmeltScenarioSupport.LockKey(weapon, better);
                SmithingSession.ExcludedStacks.Add(leftOutKey);
                fixture.RefillStamina();
                yield return ScenarioStep.Ticks(5);

                var crafting = new CraftingRef();
                foreach (ScenarioStep step in CraftingEntry.Enter(ctx, "crafting", crafting))
                {
                    yield return step;
                }

                if (!crafting.IsUp)
                {
                    yield break;
                }

                crafting.Vm.ExecuteSwitchToSmelting();
                yield return ScenarioStep.Ticks(3);
                BulkScenarioSupport.CheckHintWidget(ctx, "tab", crafting);

                SmeltingItemVM plain = Select(crafting, weapon, null);
                SmeltingItemVM locked = FindStack(crafting, weapon, fine);
                ctx.Check("setup.stacks", plain != null && locked != null && locked.IsLocked && !plain.IsLocked,
                    "an unlocked plain stack and a locked Fine stack of " + weapon.StringId + " are listed",
                    "plain " + (plain != null) + ", locked stack " + (locked != null) + ", locked flag " + (locked != null && locked.IsLocked));
                SmeltingItemVM unlockedFine = FindStack(crafting, weapon, better);
                ctx.Check("setup.unlocked-fine", unlockedFine != null && !unlockedFine.IsLocked,
                    "an unlocked stack of " + weapon.StringId + " is listed",
                    "listed " + (unlockedFine != null) + ", locked flag " + (unlockedFine != null && unlockedFine.IsLocked));
                if (plain == null || locked == null || unlockedFine == null)
                {
                    yield break;
                }

                yield return ScenarioStep.Ticks(2);
                ctx.Check("setup.selected", crafting.Vm.Smelting.CurrentSelectedItem == plain && crafting.Vm.IsMainActionEnabled,
                    "the plain stack is selected and the main action enabled", "main action " + crafting.Vm.IsMainActionEnabled);

                var capture = new InquiryCapture();

                // 1. Plain click (AC3): exactly vanilla - one smelt, no question, no BULK line, session flag untouched.
                foreach (ScenarioStep step in ClickCapturing(ctx, "plain", crafting, BulkModifier.None, capture, false))
                {
                    yield return step;
                }

                int afterPlain = PlainCount - 1;
                ctx.Check("plain.one-smelt", Count(fixture, weapon, null) == afterPlain && capture.Count == 0,
                    "a plain click smelts exactly once and asks nothing", "left " + Count(fixture, weapon, null) + ", inquiries " + capture.Count);
                ctx.Check("plain.no-bulk-line", BulkScenarioSupport.BulkLines(logTail).Count == 0, "a plain click writes no BULK line",
                    BulkScenarioSupport.Describe(BulkScenarioSupport.BulkLines(logTail)));

                // 2. Fresh session, Shift: asks first (the one screenshot), names exactly what goes, smelts nothing until answered.
                plain = Select(crafting, weapon, null);
                yield return ScenarioStep.Ticks(2);
                foreach (ScenarioStep step in ClickCapturing(ctx, "shift-first", crafting, BulkModifier.Shift, capture, true))
                {
                    yield return step;
                }

                string expected = "Smelt up to " + afterPlain + " items: " + afterPlain + "x " + plain.Name + "? Locked and protected items are skipped.";
                InquiryData shown = capture.Data;
                string text = shown == null ? string.Empty : shown.Text;
                ctx.Check("confirm.shown-once", capture.Count == 1 && shown != null && shown.IsAffirmativeOptionShown && shown.AffirmativeAction != null,
                    "a fresh session's first Shift click shows exactly one confirmation with a Yes action", capture.Count + " inquiries" + (shown == null ? string.Empty : ", '" + shown.TitleText + "'"));
                ctx.Check("confirm.text", text.Contains(expected), "the text reads exactly '" + expected + "'", text);
                ctx.Log("same item, two stacks: unlocked '" + plain.Name + "' x" + afterPlain + ", locked '" + locked.Name + "' x" + LockedCount);
                ctx.Check("confirm.locked-not-listed", !text.Contains(LockedCount + "x ") && text.Contains("Smelt up to " + afterPlain + " items"), "the locked stack (" + LockedCount + " pieces) is not named in the text", text);
                ctx.Check("confirm.fine-not-listed", !text.Contains(UnlockedFineCount + "x "), "the left-out stack (" + UnlockedFineCount + " pieces) is not named in the text", text);
                ctx.Check("confirm.nothing-smelted-yet", Count(fixture, weapon, null) == afterPlain, "nothing is smelted before the answer", Count(fixture, weapon, null).ToString());
                if (shown == null || shown.AffirmativeAction == null || shown.NegativeAction == null)
                {
                    yield break;
                }

                // 3. "No": nothing happens, the session flag stays unset.
                InformationManager.HideInquiry();
                shown.NegativeAction();
                yield return ScenarioStep.Ticks(2);
                ctx.Check("no.nothing-smelted", Count(fixture, weapon, null) == afterPlain, "answering No smelts nothing", Count(fixture, weapon, null).ToString());
                ctx.Check("no.flag-unset", !SmithingSession.BulkSmeltConfirmed, "answering No leaves the once-per-session flag unset", SmithingSession.BulkSmeltConfirmed.ToString());

                // 4. Ctrl asks again (the flag is still unset); Yes smelts the rest of the unlocked stack only.
                plain = Select(crafting, weapon, null);
                yield return ScenarioStep.Ticks(2);
                capture.Reset();
                foreach (ScenarioStep step in ClickCapturing(ctx, "ctrl", crafting, BulkModifier.Ctrl, capture, false))
                {
                    yield return step;
                }

                shown = capture.Data;
                ctx.Check("ctrl.asks-again", capture.Count == 1 && shown != null && shown.AffirmativeAction != null, "Ctrl asks again after a No", capture.Count + " inquiries");
                if (shown == null || shown.AffirmativeAction == null)
                {
                    yield break;
                }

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

                ctx.Check("confirm.yes-ran", failure == null, "the inquiry's Yes action ran without an exception", failure ?? "ok");
                yield return ScenarioStep.Ticks(3);

                ctx.Check("ctrl.plain-smelted", Count(fixture, weapon, null) == 0, "the unlocked stack is smelted completely", Count(fixture, weapon, null).ToString());
                ctx.Check("ctrl.locked-kept", Count(fixture, weapon, fine) == LockedCount, "the locked Fine stack of the same item is untouched (" + LockedCount + ")", Count(fixture, weapon, fine).ToString());
                ctx.Check("ctrl.fine-kept", Count(fixture, weapon, better) == UnlockedFineCount, "the left-out stack of the same item is untouched (" + UnlockedFineCount + ")", Count(fixture, weapon, better).ToString());
                ctx.Check("ctrl.other-kept", Count(fixture, other, null) == OtherCount, "the other weapon kind is untouched (" + OtherCount + ")", Count(fixture, other, null).ToString());
                ctx.Check("session.flag", SmithingSession.BulkSmeltConfirmed, "answering Yes arms the once-per-session flag", SmithingSession.BulkSmeltConfirmed.ToString());

                // 5. Shift later in the session: no new question, exactly 5 of 7.
                fixture.Roster.AddToCounts(weapon, ShiftStock);
                fixture.RefillStamina();
                crafting.Vm.ExecuteSwitchToRefinement();
                crafting.Vm.ExecuteSwitchToSmelting();
                crafting.Vm.Smelting.RefreshList();
                plain = Select(crafting, weapon, null);
                yield return ScenarioStep.Ticks(3);
                ctx.Check("shift.setup", plain != null && crafting.Vm.IsMainActionEnabled, "the new plain stack is selected and the main action enabled",
                    "stack " + (plain != null) + ", main action " + crafting.Vm.IsMainActionEnabled);

                capture.Reset();
                foreach (ScenarioStep step in ClickCapturing(ctx, "shift", crafting, BulkModifier.Shift, capture, false))
                {
                    yield return step;
                }

                ctx.Check("shift.no-new-question", capture.Count == 0, "no second confirmation in the same session", capture.Count + " new inquiries");
                ctx.Check("shift.five-smelted", Count(fixture, weapon, null) == ShiftStock - 5, "Shift smelts exactly 5 of " + ShiftStock, "left " + Count(fixture, weapon, null));
                ctx.Check("shift.locked-kept", Count(fixture, weapon, fine) == LockedCount, "the locked Fine stack is still untouched", Count(fixture, weapon, fine).ToString());
                ctx.Check("shift.fine-kept", Count(fixture, weapon, better) == UnlockedFineCount, "the left-out stack is still untouched", Count(fixture, weapon, better).ToString());

                // 6. A locked selection: Shift does nothing (no silent switch to another stack).
                locked = Select(crafting, weapon, fine);
                yield return ScenarioStep.Ticks(2);
                capture.Reset();
                foreach (ScenarioStep step in ClickCapturing(ctx, "locked", crafting, BulkModifier.Shift, capture, false))
                {
                    yield return step;
                }

                ctx.Check("locked.nothing-smelted", Count(fixture, weapon, fine) == LockedCount && Count(fixture, weapon, null) == ShiftStock - 5 && capture.Count == 0,
                    "with the locked stack selected Shift smelts nothing and asks nothing",
                    "locked " + Count(fixture, weapon, fine) + ", plain " + Count(fixture, weapon, null) + ", inquiries " + capture.Count);

                List<ProofLine> lines = BulkScenarioSupport.BulkLines(logTail);
                ProofLine ctrlLine = lines.FirstOrDefault(l => l.Has("mode", "ctrl"));
                ProofLine shiftLine = lines.FirstOrDefault(l => l.Has("mode", "shift"));
                ctx.Check("proof.ctrl", ctrlLine != null && ctrlLine.Has("action", "smelt") && ctrlLine.Has("done", afterPlain.ToString()) && ctrlLine.Has("stop", "items"),
                    "BULK action=smelt mode=ctrl done=" + afterPlain + " stop=items", ctrlLine == null ? "none" : ctrlLine.Raw);
                ctx.Check("proof.shift", shiftLine != null && shiftLine.Has("action", "smelt") && shiftLine.Has("done", "5") && shiftLine.Has("stop", "cap"),
                    "BULK action=smelt mode=shift done=5 stop=cap", shiftLine == null ? "none" : shiftLine.Raw);

                int plainLeft = ShiftStock - 5;

                // 7. A left-out (unlocked) selection: Shift smelts nothing and says why.
                Select(crafting, weapon, better);
                yield return ScenarioStep.Ticks(2);
                capture.Reset();
                foreach (ScenarioStep step in ClickCapturing(ctx, "fine", crafting, BulkModifier.Shift, capture, false))
                {
                    yield return step;
                }

                ctx.Check("fine.nothing-smelted", Count(fixture, weapon, better) == UnlockedFineCount && Count(fixture, weapon, null) == plainLeft && capture.Count == 0,
                    "with the left-out stack selected Shift smelts nothing and asks nothing",
                    "fine " + Count(fixture, weapon, better) + ", plain " + Count(fixture, weapon, null) + ", inquiries " + capture.Count);
                ctx.Check("fine.message", capture.SaidNothingToSmelt(), "the player is told there is nothing to smelt",
                    string.Join(" | ", capture.Messages));

                // 8. Max Smelt Value one below the weapon's value: the normal unlocked stack survives a bulk smelt.
                int maxValueBefore = fixture.Settings.MaxSmeltValue;
                fixture.Settings.MaxSmeltValue = weapon.Value - 1;
                SmithingSuiteMcmSettings.Apply();
                fixture.RefillStamina();
                Select(crafting, weapon, null);
                yield return ScenarioStep.Ticks(2);
                capture.Reset();
                foreach (ScenarioStep step in ClickCapturing(ctx, "max-value", crafting, BulkModifier.Ctrl, capture, false))
                {
                    yield return step;
                }

                ctx.Check("max-value.nothing-smelted", weapon.Value > 1 && Count(fixture, weapon, null) == plainLeft && capture.Count == 0 && capture.SaidNothingToSmelt(),
                    "with Max Smelt Value " + (weapon.Value - 1) + " (below the weapon's value) Ctrl smelts no normal piece, only the message",
                    "plain " + Count(fixture, weapon, null) + " of " + plainLeft + ", inquiries " + capture.Count + ", messages: " + string.Join(" | ", capture.Messages));
                fixture.Settings.MaxSmeltValue = maxValueBefore;
                SmithingSuiteMcmSettings.Apply();

                // 9. Only one normal piece and the left-out stack are left: after Ctrl took the piece, vanilla's selection jumps
                // to the left-out stack, which must stay.
                fixture.Roster.AddToCounts(new EquipmentElement(weapon, fine), -LockedCount);
                fixture.Roster.AddToCounts(other, -OtherCount);
                fixture.Roster.AddToCounts(weapon, 1 - plainLeft);
                fixture.RefillStamina();
                crafting.Vm.ExecuteSwitchToRefinement();
                crafting.Vm.ExecuteSwitchToSmelting();
                crafting.Vm.Smelting.RefreshList();
                Select(crafting, weapon, null);
                yield return ScenarioStep.Ticks(3);
                capture.Reset();
                foreach (ScenarioStep step in ClickCapturing(ctx, "jump", crafting, BulkModifier.Ctrl, capture, false))
                {
                    yield return step;
                }

                SmeltingItemVM after = crafting.Vm.Smelting.CurrentSelectedItem;
                ctx.Check("jump.selection-on-fine", after != null && after.EquipmentElement.Item == weapon && after.EquipmentElement.ItemModifier == better,
                    "after the last normal piece the selection is on the left-out stack", after == null ? "none" : after.Name);
                ctx.Check("jump.fine-kept", Count(fixture, weapon, null) == 0 && Count(fixture, weapon, better) == UnlockedFineCount,
                    "Ctrl smelts the last normal piece and leaves the left-out stack (" + UnlockedFineCount + ")",
                    "plain " + Count(fixture, weapon, null) + ", fine " + Count(fixture, weapon, better));
                fixture.Roster.AddToCounts(weapon, plainLeft);

                // Slice 15 reserve: the fixture pins it to 0 above; with 5, Ctrl smelts only while charcoal stays at or above it.
                SmeltingItemVM reservePlain = null;
                int[] smeltOutput = model.GetSmeltingOutputForItem(weapon);
                bool hasOutput = smeltOutput != null && smeltOutput.Length > SmeltScenarioSupport.CharcoalOrdinal;
                ctx.Check("reserve.setup-output", hasOutput, "the smithing model returns a smelt output with a charcoal slot for " + weapon.StringId,
                    smeltOutput == null ? "null" : "length " + smeltOutput.Length);
                int charcoalDelta = hasOutput ? smeltOutput[SmeltScenarioSupport.CharcoalOrdinal] : 0;
                ctx.Check("reserve.setup-delta", hasOutput && charcoalDelta < 0, "smelting " + weapon.StringId + " consumes charcoal", charcoalDelta.ToString());
                if (charcoalDelta < 0)
                {
                    SmithingSuiteConfig.CharcoalReserve = ReserveSetting;
                    SmithingSuiteMcmSettings.Apply();
                    int target = ReserveSetting - charcoalDelta; // exactly one smelt fits above the reserve
                    int current = SmeltScenarioSupport.CountItem(fixture.Roster, DefaultItems.Charcoal);
                    fixture.Roster.AddToCounts(DefaultItems.Charcoal, target - current);
                    fixture.RefillStamina();
                    crafting.Vm.ExecuteSwitchToRefinement();
                    crafting.Vm.ExecuteSwitchToSmelting();
                    crafting.Vm.Smelting.RefreshList();
                    reservePlain = Select(crafting, weapon, null);
                    yield return ScenarioStep.Ticks(3);
                    int plainBefore = Count(fixture, weapon, null);
                    int linesBefore = BulkScenarioSupport.BulkLines(logTail).Count;
                    capture.Reset();
                    foreach (ScenarioStep step in ClickCapturing(ctx, "reserve", crafting, BulkModifier.Ctrl, capture, false))
                    {
                        yield return step;
                    }

                    int charcoalLeft = SmeltScenarioSupport.CountItem(fixture.Roster, DefaultItems.Charcoal);
                    List<ProofLine> reserveLines = BulkScenarioSupport.BulkLines(logTail);
                    ProofLine reserveLine = reserveLines.Count > linesBefore ? reserveLines.Last() : null;
                    ctx.Check("bulk.smelt-keeps-reserve",
                        reservePlain != null && plainBefore - Count(fixture, weapon, null) == 1 && charcoalLeft == ReserveSetting && reserveLine != null && reserveLine.Has("stop", "reserve"),
                        "with reserve " + ReserveSetting + " and charcoal for one smelt above it, Ctrl smelts exactly 1, charcoal ends at " + ReserveSetting + ", BULK stop=reserve",
                        "smelted " + (plainBefore - Count(fixture, weapon, null)) + ", charcoal " + charcoalLeft + ", " + (reserveLine == null ? "no new BULK line" : reserveLine.Raw));
                    ctx.Check("bulk.smelt-reserve-message", capture.SaidReserve(ReserveSetting), "a reserve stop tells the player: 'keeping " + ReserveSetting + " charcoal'",
                        capture.Messages.Count == 0 ? "no message" : string.Join(" | ", capture.Messages));

                    // The question respects the reserve (fresh session): charcoal for 2 smelts above it, 4 pieces -> "Smelt up to 2 items: 2x ...".
                    fixture.Roster.AddToCounts(weapon, 3);
                    fixture.Roster.AddToCounts(DefaultItems.Charcoal, 2 * -charcoalDelta - (SmeltScenarioSupport.CountItem(fixture.Roster, DefaultItems.Charcoal) - ReserveSetting));
                    fixture.RefillStamina();
                    crafting.Vm.ExecuteSwitchToRefinement();
                    crafting.Vm.ExecuteSwitchToSmelting();
                    crafting.Vm.Smelting.RefreshList();
                    plain = Select(crafting, weapon, null);
                    yield return ScenarioStep.Ticks(3);
                    SmithingSession.BulkSmeltConfirmed = false;
                    capture.Reset();
                    foreach (ScenarioStep step in ClickCapturing(ctx, "reserve-ask", crafting, BulkModifier.Ctrl, capture, false))
                    {
                        yield return step;
                    }

                    string capped = "Smelt up to 2 items: 2x " + plain.Name + "? Locked and protected items are skipped.";
                    ctx.Check("bulk.smelt-question-respects-reserve", capture.Count == 1 && capture.Data != null && capture.Data.Text.Contains(capped),
                        "with 4 pieces but charcoal for 2 above the reserve the question reads '" + capped + "'",
                        capture.Count + " inquiries, " + (capture.Data == null ? "none" : capture.Data.Text));
                    if (capture.Data != null && capture.Data.NegativeAction != null)
                    {
                        InformationManager.HideInquiry();
                        capture.Data.NegativeAction();
                    }

                    // Charcoal exactly at the reserve: no question at all, only the reason.
                    fixture.Roster.AddToCounts(DefaultItems.Charcoal, ReserveSetting - SmeltScenarioSupport.CountItem(fixture.Roster, DefaultItems.Charcoal));
                    crafting.Vm.ExecuteSwitchToRefinement();
                    crafting.Vm.ExecuteSwitchToSmelting();
                    crafting.Vm.Smelting.RefreshList();
                    plain = Select(crafting, weapon, null);
                    yield return ScenarioStep.Ticks(3);
                    int plainNow = Count(fixture, weapon, null);
                    capture.Reset();
                    foreach (ScenarioStep step in ClickCapturing(ctx, "reserve-none", crafting, BulkModifier.Ctrl, capture, false))
                    {
                        yield return step;
                    }

                    ctx.Check("bulk.smelt-no-question-at-reserve", capture.Count == 0 && capture.SaidReserve(ReserveSetting) && Count(fixture, weapon, null) == plainNow,
                        "with charcoal at the reserve there is no question, only the reserve message, and nothing is smelted",
                        capture.Count + " inquiries, messages: " + string.Join(" | ", capture.Messages) + ", plain " + Count(fixture, weapon, null) + " of " + plainNow);
                }

                foreach (ScenarioStep step in BulkScenarioSupport.CloseCrafting(ctx, crafting))
                {
                    yield return step;
                }

                foreach (ScenarioStep step in TownFixture.LeaveTown())
                {
                    yield return step;
                }
            }
            finally
            {
                ModifierKeys.Override = null;
                InformationManager.HideInquiry();
                BulkScenarioSupport.PopCrafting();
                SmithingSession.BulkSmeltConfirmed = confirmedBefore;
                if (leftOutKey != null)
                {
                    SmithingSession.ExcludedStacks.Remove(leftOutKey);
                }

                if (viewData != null && locksBefore != null)
                {
                    SmeltScenarioSupport.RestoreStep(ctx, "locks", () => viewData.SetInventoryLocks(locksBefore));
                }

                fixture.Restore(ctx);
                TownFixture.LeaveTownNow();
            }
        }

        private sealed class InquiryCapture
        {
            public InquiryData Data;
            public int Count;
            public readonly List<string> Messages = new List<string>();

            public void Reset()
            {
                Data = null;
                Count = 0;
                Messages.Clear();
            }

            public bool SaidNothingToSmelt()
            {
                return Messages.Any(m => m.Contains("Nothing to smelt") && m.Contains("worth more than Max Smelt Value"));
            }

            public bool SaidReserve(int reserve)
            {
                return Messages.Any(m => m.Contains("keeping " + reserve + " charcoal"));
            }
        }

        // A real click with the inquiries captured (the harness closes them on its own); optionally the scenario's one screenshot
        // right after the click.
        private static IEnumerable<ScenarioStep> ClickCapturing(IScenarioContext ctx, string name, CraftingRef crafting, BulkModifier modifier,
            InquiryCapture capture, bool screenshot)
        {
            Action<InquiryData, bool, bool> handler = (data, pause, prioritize) =>
            {
                capture.Data = data;
                capture.Count++;
            };
            Action<InformationMessage> messages = message => capture.Messages.Add(message.Information);
            InformationManager.OnShowInquiry += handler;
            InformationManager.DisplayMessageInternal += messages;
            try
            {
                foreach (ScenarioStep step in BulkScenarioSupport.ClickMain(ctx, name, crafting, modifier))
                {
                    yield return step;
                }

                if (screenshot)
                {
                    foreach (ScenarioStep step in ctx.Screenshot("bulk-smelt-confirm"))
                    {
                        yield return step;
                    }
                }

                yield return ScenarioStep.Ticks(3);
            }
            finally
            {
                InformationManager.OnShowInquiry -= handler;
                InformationManager.DisplayMessageInternal -= messages;
            }
        }

        private static int Count(OverviewFixture fixture, ItemObject item, ItemModifier modifier)
        {
            return SmeltScenarioSupport.CountStack(fixture.Roster, item, modifier);
        }

        private static SmeltingItemVM FindStack(CraftingRef crafting, ItemObject item, ItemModifier modifier)
        {
            return crafting.Vm.Smelting.SmeltableItemList.FirstOrDefault(i =>
                i.EquipmentElement.Item == item && i.EquipmentElement.ItemModifier == modifier);
        }

        private static SmeltingItemVM Select(CraftingRef crafting, ItemObject item, ItemModifier modifier)
        {
            SmeltingItemVM stack = FindStack(crafting, item, modifier);
            if (stack != null)
            {
                stack.ExecuteSelection();
            }

            return stack;
        }
    }
}
