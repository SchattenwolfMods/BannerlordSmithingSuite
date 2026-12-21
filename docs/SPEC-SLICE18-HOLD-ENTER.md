# Slice 18 - Hold Enter to repeat the main action (T-0680)

## Problem
In vanilla 1.5.7 the Enter key on the smithing screen runs the main action once, on release:
`GauntletCraftingScreen.OnFrameTick` calls `CraftingVM.ExecuteConfirm()` when `IsHotKeyReleasedInAnyLayer("Confirm")`
(SandBox.GauntletUI.dll, decompiled). Holding Enter does nothing more. Player feedback: holding Enter should keep
smelting, refining or crafting.

Legend: `[V-BIN]` read in the decompiled 1.5.7 DLL (ilspycmd), `[A]` assumption the rig scenario must prove.

### Vanilla facts this slice builds on
- V1 `[V-BIN]` `GauntletCraftingScreen.OnFrameTick`: returns early while a text field has focus
  (`IsFocusedOnInput()` on the scene or Gauntlet layer, keyboard only); otherwise `Exit` released -> `ExecuteCancel`,
  else `Confirm` released -> `ExecuteConfirm` (+ success sound when `isMainActionExecuted`). There is no "held" handling.
- V2 `[V-BIN]` `CraftingVM.ExecuteConfirm`: with the crafting history open it confirms the history; else, only when the
  order popup, weapon class popup and hero popup are all closed: `WeaponDesign.IsInFinalCraftingStage` ->
  `CraftingResultPopup.ExecuteFinalizeCrafting()` if `CanConfirm`; otherwise `ExecuteMainAction()` **only if
  `IsMainActionEnabled`**. So the same Enter release smelts, refines, crafts, or confirms the open result popup.
- V3 `[V-BIN]` `CraftingVM.ExecuteMainAction`: Smelt tab -> `Smelting.TrySmeltingSelectedItems(hero)`; Refine tab ->
  `Refinement.ExecuteSelectedRefinement(hero)`; crafting tab (campaign) -> returns if `!HaveMaterialsNeeded() ||
  !HaveEnergy()`, else creates the weapon (`CreateCraftedWeaponInFreeBuildMode` / `...InCraftingOrderMode`), sets
  `WeaponDesign.IsInFinalCraftingStage = true` and opens the result popup (`CreateCraftingResultPopup`). It does not
  check `IsMainActionEnabled` itself.
- V4 `[V-BIN]` `CraftingVM.HaveEnergy`: stamina `> 10`; `HaveMaterialsNeeded`: no `PlayerCurrentMaterials` entry with
  `ResourceChangeAmount + ResourceAmount < 0`. `RefreshEnableMainAction` (called by the private `UpdateAll`) combines
  both, plus the tab's selection, unlocked pieces and `WeaponDesign.CanCompleteOrder()`. `IsMainActionEnabled` has a
  public setter.
- V5 `[V-BIN]` `WeaponDesignResultPopupVM`: the name field starts with the generated name (item modifier applied);
  `CanConfirm` starts as the name check `CampaignUIHelper.IsStringApplicableForItemName(ItemName)` (the ctor sets
  `ItemName` before `IsInOrderMode`); only later updates in order mode set it to true;
  `ExecuteFinalizeCrafting` names the item, runs `WeaponDesignVM.ExecuteFinalizeCrafting` and shows the vanilla
  "added to inventory" quick message (free build).
- V6 `[V-BIN]` `WeaponDesignVM.ExecuteFinalizeCrafting`: in order mode it completes the order
  (`ICraftingCampaignBehavior.CompleteOrder`), then selects the next enabled order or opens the free-build tab - the
  design changes. In free build it re-applies the weapon class and keeps blade/guard/handle/pommel sizes
  (`RefreshWeaponDesignMode(null, classIndex)`). `[A]` the selected pieces stay too, so the next craft is the same design.
- V7 `[V-BIN]` `GauntletQueryManager.OnEarlyTick` (Native): an open inquiry accepts its OK button on
  `IsHotKeyReleased("Confirm")`. An inquiry shown while Enter is still held would be accepted by the release.
- V8 `[V-BIN]` `TaleWorlds.MountAndBlade.Module.OnApplicationTick` calls every `MBSubModuleBase.OnApplicationTick(dt)`
  once per frame; `ScreenManager.Tick` calls `TopScreen.FrameTick`. Their relative order in a frame is not visible in
  managed code (both are called from the engine), so the design must not depend on it.
- V9 Costs (Slice 16, unchanged): smelt 10, refine 6, craft 10 + 5 x tier; the engine clamps stamina at 0.

## Decisions (adopted per standing approval, coordinator plan D, 2026-12-16)
- D1 Holding Enter on the smithing screen repeats the main action of the current tab: Smelt, Refine, and Crafting
  (forging). Repeats start after the key has been held for **400 ms** and then run every **333 ms** (about 3 per
  second), one action per step. Shift / Ctrl (Slice 16) are not read for the hold and never apply to crafting.
- D2 A short press stays exactly vanilla: below 400 ms the mod does nothing at all, and vanilla's release action (V1)
  runs as always. A hold that reached 400 ms is the mod's: its first repeat is the first action, and vanilla's release
  action is suppressed so a hold never does one extra, unchecked action. Suppression without Harmony: while a hold run
  is active and for 2 ticks after the release, the mod sets `CraftingVM.IsMainActionEnabled = false` at the end of
  every tick, so `ExecuteConfirm` does nothing (V2). Vanilla does **not** recompute the flag per tick (`UpdateAll` runs
  only from the constructor, tab switches, `ExecuteMainAction`, the smelt callback and `UpdateCraftingHero`), and the
  Slice 16 steppers read it, so the mod restores the real state itself: it calls vanilla's `UpdateAll` before every
  step's check (`HoldRun` `beforeCheck`) and once on settle. The forced value therefore only exists between steps.
  (Rig SMHOLD 20261221-182943-c5d9 showed the bug without this: smelt/refine `done=1 stop=materials`.) The
  2-tick tail makes this independent of the tick order (V8). Visible side effect: the main button looks disabled while
  Enter is held. The hold does not start while a result popup, the crafting history, the order / weapon class / hero
  popup, an inquiry or a text field is open, nor when the key was already down when the screen opened (it must be seen
  up once first) - in those cases Enter stays vanilla.
- D3 Every repeat goes through the same vanilla path as a single click and is checked before it runs (Slice 16
  `IBulkStepper`): Smelt and Refine reuse the Slice 16 steppers unchanged (stamina > 10, materials, the selected item
  kind, locked items skipped, charcoal reserve `SmithingSuiteConfig.CharcoalReserve` through `BulkCharcoalReserve`, stop
  `reserve` with the same player message). Crafting calls `CraftingVM.ExecuteMainAction()` (V3) after checking stamina
  > 10, materials (V4), unlocked pieces / order completable; the charcoal reserve does **not** apply to crafting (the
  reserve exists so the player can still craft; holding Enter to craft is the player spending it).
- D4 Crafting result popups are confirmed automatically during the repeat: right after each craft the mod calls
  `CraftingResultPopup.ExecuteFinalizeCrafting()` when `CanConfirm` (V5), keeping vanilla's generated name. If it cannot
  confirm, the popup stays open and the hold stops (`blocked`). The crafted items land in the inventory exactly as from a
  click (V3/V5). Order mode (adopted per standing approval, review 2026-12-21): the popup of the craft that completes the
  order is **not** confirmed; the run ends at once with `order` and the popup stays open so the player sees the reward.
  Because `ExecuteConfirm` confirms an open popup when `CanConfirm` (V2), the mod also holds that popup's `CanConfirm`
  false during the suppression window and on settle writes back exactly the value it had when the hold took the popup
  (vanilla's own value, V5).
- D5 Crafting by hold asks once per game session (in memory only, `SmithingSession.HoldCraftConfirmed`, not saved, not
  cleared by a campaign load). Smelting by hold uses the Slice 16 smelt confirmation and its flag
  (`SmithingSession.BulkSmeltConfirmed`), with the Slice 16 question text for "as many as possible" (count, item names,
  reserve-capped). Refining asks nothing. Because of V7 the question is shown only after the suppression window and only
  while the **physical** key is up (`ConfirmKey` read without any screen gating, `HoldPolicy.MayAsk`), and not while
  another inquiry is open; otherwise it stays pending and is asked on a later tick (covers a quick second press and a
  hold that ended because the screen was briefly not ready). A pending question is dropped when the tab no longer shows
  the action that raised it or after 3 s (`HoldPolicy.KeepQuestion`), so it never appears out of context. The hold that
  triggered it does nothing else. "Yes" arms the flag and tells the player
  to hold Enter again; "No" leaves it unset.
- D6 A hold run stops on release, or when the next step is impossible: `materials`, `stamina`, `reserve` (smelt/refine),
  `items` (no unlocked item of the kind left), `order` (crafting in order mode: after the order is completed, V6, the
  run ends because the design changes), `blocked` (crafting: pieces not unlocked, order cannot be completed, popup
  cannot be confirmed, or the tab changed), `noprogress` (a step changed nothing), `cap` (safety ceiling 500),
  `error`. A run that stopped stays stopped until Enter is released.
- D7 Tick source without Harmony: `SmithingSuiteSubModule.OnApplicationTick` (V8) forwards to the active hold
  controller, a UIExtenderEx mixin on `CraftingVM` (`HoldEnterMixin`) that registers itself when the crafting screen's
  view model is built and unregisters in `OnFinalize`. It acts only while the top screen is the crafting screen
  (`ICraftingStateHandler`) and the active game state is `CraftingState`. Time is the sum of the tick `dt`.
- D8 Input through an engine-free abstraction with a test override (`ConfirmKey`, like `ModifierKeys` in Slice 16):
  the engine source reads `InputKey.Enter` or `InputKey.NumpadEnter`. A gamepad stays vanilla.
- D9 MCM toggle "Hold Enter to repeat" (General group), default ON, EN/DE; OFF = Enter is exactly vanilla. Bridged
  through `SmithingSuiteConfig.HoldEnterRepeat`, applied when the crafting screen opens; listed in the CONFIG line
  (`hold_enter=on|off`).
- D10 Proof log: one line per hold run, `HOLD action=smelt|refine|craft item|recipe|design="..." done=N
  stop=<D6 code> stamina=a->b`; the craft question writes `UI ... result="hold craft confirm shown|confirmed|declined"`.
- D11 Engine-free logic in `src/Logic/HoldRepeat.cs` (timing state machine, run with stop reasons, confirmation rule);
  no save data, no new prefab.
- D12 Slice 17's "Refine missing" button (`SmithingSuiteRefineMissingButton`, DesignMissingPanel.xml on main 1d2b9f1)
  binds only `Command.Click="ExecuteRefineMissing"` and no hotkey; the hold calls only `CraftingVM.ExecuteMainAction`, so
  Enter never triggers it. Its reserve question is an inquiry, during which the hold is paused (D2). The rig checks that a
  craft hold writes no `RUN source=design-missing`.

## Acceptance criteria
- AC1 Unit tests (engine-free): hold threshold (no action below 400 ms, the first at 400 ms), repeat rate (333 ms, at
  most one step per tick, no burst after a lag spike), stop reasons (release, blocked step, no progress, cap), vanilla
  release suppression window (active while running/stopped and 2 ticks after the release, never for a short press),
  key held at attach ignored until seen up, the craft confirmation-once rule, the HOLD proof line.
- AC2 Rig scenario `smithing.hold-enter` (suite SMHOLD), key state through `ConfirmKey.Override`, real ticks: smelt and
  refine repeat at about 3 per second and stop on release; vanilla's release action (`ExecuteConfirm`, called the way
  the screen does) does nothing after a hold; a short press does exactly one action; crafting asks once after the
  release, then a hold repeats the same design, auto-confirms every result popup and stops on `materials`; HOLD proof
  lines are written. One screenshot: `hold-enter-craft-confirm`.
- AC3 With the MCM toggle off, holding Enter is exactly vanilla.
- AC4 EN/DE strings; CHANGELOG, README and tests/InGame/README.md updated; the existing unit tests stay green.
