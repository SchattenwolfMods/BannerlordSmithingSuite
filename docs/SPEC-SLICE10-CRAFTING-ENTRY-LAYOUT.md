# Smithing Suite - Slice 10: open the Smithy overview from the crafting screen, clearer layout

Ticket: T-0627 (vault). Follows Slice 9 (`docs/SPEC-SLICE9-OVERVIEW-UX.md`, T-0624) and the cross-mod rule T-0622
(fewer menu entries and popups). Rubric: `docs/design/PRINZIPIEN.md` (copy of the workspace source).

Legend: `[V-BIN]` checked in the decompiled game DLL or prefab, `[A]` assumption that a rig check must prove.

## Problem

1. After Slice 9 the town menu shows two smithing entries: vanilla "Enter smithy" and our "Plan smithing...".
   The owner: "I just find it silly that there are two buttons for it. One for Plan Smithy and one for the
   normal one." Smithing planning belongs where the player already is: the crafting screen.
2. Owner feedback on the overview layout: the "Protected stacks (N) - click to hide" bar floats between blocks and
   reads as part of the wrong one; the page lacks a clear hierarchy. The selectable "Planned actions" are liked.

## Decisions (adopted per standing approval unless marked)

### E - Entry point

- E1 (revised by the owner, via coordinator) The town option `smithingsuite_overview` ("Plan smithing...", its
  consequence `OverviewTownConsequence`, string `SmithingSuite_Overview_MenuOption`) is removed. In its place,
  at the same anchor (directly after vanilla `town_smithy`, `FindIndexAfterOption` kept), exactly ONE option
  `smithingsuite_auto`: "Smelt and refine automatically" / "Automatisch einschmelzen und veredeln", a one-click
  run like AutoTrader's "Automatically trade wares":
  - Runs the automatic plan at once, without the window: `SmithingRun.Preview(connector, options, trace,
    SmithingSession.ExcludedStacks)` then `SmithingRun.Execute(connector, preview, options, trace)` (the same
    path the window's run button uses), inside `SmithingLog.BeginRun/EndRun`, after `SmithingSuiteMcmSettings.Apply()`.
  - Respects the session's left-out stacks: the window's exclusion set moves from `SmithyOverviewVM._excluded`
    into a session store `SmithingSession.ExcludedStacks` (static, in memory, never saved; cleared on campaign
    load/new game). The window reads and writes it; stale keys are pruned exactly as today.
  - Result: one green chat line per smith that worked (existing `HeroSummaryMessage`), else one line "nothing
    to do" or "the game refused the planned actions" (restore `NothingToDoMessage` / `ActionsRefusedMessage`
    from `a1c1776^`), and `RunFailedMessage` on exception. No inquiry popup: the owner asked for one click
    like AutoTrader; PRINZIPIEN principle 4 (confirm irreversible actions) is deliberately not applied here,
    because the window is the confirm path and the menu entry's hint states what a click does (adopted per
    standing approval, reported to the coordinator).
  - Condition: the Craft access gate with its disabled tooltip (`SmithingTownCondition`, unchanged), plus a
    hint: "Smelts and refines with every smith in your party right now, using the same plan as the Smithy
    overview. Weapons you left out there are kept. Open the overview from the crafting screen."
  - Exactly two smithing entries in the town menu: `town_smithy`, then `smithingsuite_auto`.
- E2 A button "Smithy overview" is inserted into the vanilla crafting screen (`Crafting.xml`, root
  `CraftingScreenWidget`, DataSource `CraftingVM` [V-BIN]) by a UIExtenderEx prefab insert (never a replace).
  It is visible in all three modes (Smelting, Crafting, Refinement), so it is not placed inside
  `RightBottomButtons` (that list is `IsVisible="@IsInCraftingMode"` [V-BIN]; the advisor button lives there).
  - Position: bottom left, directly above or below the smith selector (`CharacterSelection` [V-BIN]), never
    over vanilla controls. The first rig screenshot of all three modes decides the exact margins; candidates in
    order: (a) a child of `CraftingScreenWidget` with explicit Left/Bottom margins next to `CharacterSelection`,
    (b) a child appended to the `CharacterSelection` list.
  - Style: a vanilla button brush (`ButtonBrush1` or the brush the vanilla crafting screen uses for its small
    buttons, checked in `Crafting.xml`), text with `Popup.Button.Text`-style brush, a `HintWidget` with
    "Plan smelting and refining for all smiths in your party." (EN + DE). Id `SmithingSuiteOverviewButton`.
- E3 The button binds to a new UIExtenderEx mixin `CraftingOverviewMixin : BaseViewModelMixin<CraftingVM>`
  (same registration as `WeaponDesignAdvisorMixin`, the assembly scan in `UiExtensionBridge`). Members:
  `OverviewButtonText`, `OverviewButtonHint`, `CanOpenOverview`, `OverviewDisabledHint`,
  `ExecuteOpenSmithyOverview()`.
- E4 Craft access gate kept: `CanOpenOverview` is
  `SettlementAccessModel.CanMainHeroDoSettlementAction(Settlement.CurrentSettlement, Craft, ...)` when there is
  a current settlement; the disabled text is shown through an enabled wrapper's hint (Slice 9 pattern). With no
  current settlement (tutorial crafting) the button is disabled with "Only available in a town."
  The gate decision (allowed / denied with text / no settlement) is one small helper used by both the menu
  condition and the button, so the two cannot drift.
- E5 Window host: the overview stays its own pushed `ScreenBase` (`SmithyOverviewScreen.Open`, unchanged code
  path), now pushed on top of `GauntletCraftingScreen`. Reason: proven window code, own focus layer and input
  restriction; the crafting screen is not the top screen while the overview is open, so its own
  `OnFrameTick` Exit/Confirm handling cannot fire on our Esc [A - proven by the rig, see AC-E4].
  Alternative weighed: a `GauntletLayer` added onto the crafting screen (AutoTrader's report pattern). Rejected
  as first choice because the crafting screen polls `IsHotKeyReleasedInAnyLayer("Exit")` [V-BIN], so Esc in our
  window could also cancel crafting. Fallback only if the rig disproves E5.
- E6 Refresh after a run: `SmithyOverviewScreen.Open` takes an optional `Action onClosedAfterRun`. When the
  window closes and at least one run executed in it, the mixin refreshes the crafting VM it is attached to:
  `Smelting.RefreshList()`, `Refinement.RefreshRefinementActionsList(CurrentCraftingHero.Hero)` (public
  [V-BIN]) and the private `CraftingVM.UpdateAll()` by reflection (materials bar, costs, every hero's stamina,
  main-action enable state [V-BIN]). The reflection lookup is done once; if it fails, the mod logs once
  ("crafting screen refresh unavailable - reopen the smithy to see new stock") and does not throw.
  Alternative weighed: re-initialise the whole crafting logic (`CraftingState.InitializeLogic`) - rejected,
  resets mode and smith selection.
- E7 Without UIExtenderEx: `UiExtensionBridge` already catches the failure and logs. The message is widened to
  "UIExtenderEx unavailable - the crafting advisor and the Smithy overview button are disabled" and, once per
  campaign load, the same sentence is shown as one chat line (principle 8: short notice). No other code path
  depends on the button; the rest of the mod (behaviours, models, MCM) keeps working.

### R - Spec review fold-in (2026-12-15, binding; overrides E where they differ)

Confirmed by the review [V-BIN]: E5 is safe (only `TopScreen.FrameTick` runs; the crafting screen has no
OnActivate/OnDeactivate; the widget tree survives); E3 works like the advisor mixin (UIExtenderEx patches the
CraftingVM constructor, mixin exists before `LoadMovie("Crafting")`; initialise texts in the mixin constructor,
not in RefreshValues); the CraftingVM stays the live one for the whole crafting screen.

- R-C1 Focus: `PushScreen` deactivates the crafting layers (focus lost) and `PopScreen` does not restore it;
  GauntletCraftingScreen has no OnActivate. `SmithyOverviewScreen.Close()` therefore, right after `PopScreen`,
  calls `ScreenManager.TrySetFocus` on the last active `IsFocusLayer` layer of the new `TopScreen` (as
  MapScreen.OnActivate does). AC-E4 adds: `FocusedLayer` belongs to the crafting screen after close.
- R-C2 Stale smelting selection (material duplication): `SmeltingVM.RefreshList()` keeps a `CurrentSelectedItem`
  that is no longer in the roster; vanilla smelting it adds materials and fails to remove the weapon. After the
  refresh: if `Smelting.CurrentSelectedItem` is not in `SmeltableItemList`, set it to null (public setter).
  Likewise `Refinement.CurrentSelectedAction = null` when it became disabled. AC-E5 proves it: select the stack
  in smelting mode BEFORE opening the overview, smelt it there, close, assert `CurrentSelectedItem` is null or
  contained in the list.
- R-C3 Single point of failure: resolved by the revised E1 - the one-click town option stays and needs no
  UIExtenderEx; only the window (and the advisor) depend on it. UIExtenderEx stays `Optional="true"`. E7 text:
  "UIExtenderEx unavailable - the crafting advisor and the Smithy overview window are off; 'Smelt and refine
  automatically' in the town menu still works." Because a failed XPath or constructor patch does not throw (it
  only shows a UIExtenderEx warning), the mixin constructor logs "Smithy overview button attached" once per
  session, so absence is diagnosable in the log. The bridge stores a static failure flag; `SmithingBehavior`
  shows the chat line once on `OnAfterSessionLaunched`.
- R-W1 Refresh runs in `Close()` after `PopScreen` (and after the focus fix), inside try/catch with
  `SmithingLog.Error`. The on-closed callback is `Action<bool>`: the screen passes whether a run happened in the window
  (`SmithyOverviewVM.RunCount`, counted before Execute so partial runs count). Never from `OnFinalize`. A screen
  popped by the engine (load game, state change) calls nothing.
- R-W2/W3 Button placement: `[PrefabExtension("Crafting", "//ListPanel[@Id='CharacterSelection']")]` with
  `InsertType.Append` (next sibling, so it stays below the vanilla popups in draw order), placed ABOVE the smith
  card: `HorizontalAlignment="Left" VerticalAlignment="Bottom" MarginLeft="60" MarginBottom="~235"` (final value
  from the screenshot). Not below the card (collides with the material bar on 16:10), not inside the list
  (pushes the card, unreachable by gamepad). AC-E2 adds: button index in `CraftingScreenWidget.Children` lower
  than `CraftingHeroPopup`'s, and its rectangle overlaps no visible vanilla widget (GlobalPosition/Size), in
  all three modes.
- R-W4 Access: `SmithingBehavior` gets public `OpenOverview(Action onClosed)` (today's `OverviewTownConsequence`
  body with its catch/CloseIfOpen/Report); the mixin finds it via `Campaign.Current.GetCampaignBehavior
  <SmithingBehavior>()`. Settlement name "?" when none (unchanged). `ExecuteOpenSmithyOverview` catches and logs
  like the advisor commands. Unit-testable pure decisions go to `src/Logic`: `SmithyAccess.Decide(hasSettlement,
  canDo, shouldDisable, disabledText)` (AC-E6) and the UIExtenderEx notice selection (AC-E7).
- R-W5 Refresh order: `CraftingVM.UpdateCraftingHero(CurrentCraftingHero)` (public; refreshes skill/difficulty
  after smelting XP; resets the refinement default selection) and the refinement list refresh run ONLY when a run happened
  in the window (`ranAny`); materials, stamina, smelting list + stale clears (R-C2) and `UpdateAll` always run. Order: hero update, then
  `Smelting.RefreshList()` + R-C2 clear, `Refinement.RefreshRefinementActionsList(hero)` + R-C2 clear, then the
  private `UpdateAll` by reflection; if the reflection lookup fails, call the public `ExecuteSwitchTo<mode>` for
  the current mode instead (also ends in UpdateAll).
- R-W6 Scenarios: enter crafting through the vanilla `town_smithy` option consequence (real path), poll for
  `GauntletCraftingScreen` and the mixin (`ViewModelMixins.Get`), capture the crafting screen root BEFORE the
  click (TopScreen becomes the overview). Cleanup in `finally`: pop the overview, then the CraftingState, then
  leave town. HealthScenario/`CheckTownMenu`/`CheckSmithingOptions` check exactly `smithingsuite_auto`. Open
  crafting once per scenario part where possible (rig time). A click may need one tick to dispatch.
- R-W7 see R-C3. R1's layer fallback is dropped (the crafting screen polls its own layers' Exit; not
  interceptable); if E5 fails in the rig, stop and re-spec. Update the "town-menu run" comments in
  `SmithingBehavior.cs` and `SmithingSuiteSubModule.cs`.

### L - Layout of the Smithy overview (layout and grouping only, behaviour unchanged)

Coordinator decision: variant **B** (mock `smithing-layout/variant-b.png` in the session notes folder; the owner
sees it and may veto). Rules:

- L1 Every section is a framed panel (vanilla frame sprite/brush, no colour boxes) with a gold section header;
  its controls and hints sit inside that header.
- L2 "Protected stacks (N)" becomes its own panel; the show/hide control is a small "Show"/"Hide" button inside
  its header. Collapsed by default (`BlockedExpanded = false`); count always visible.
- L3 Plan panel header "Plan for {SMITH}" plus "untick a weapon to keep it" and the stamina use of that smith;
  groups Smelting / Refining / Left out (N) unchanged in content.
- L4 Materials table: unchanged rows dimmed, changes in the principle-6 colours and always signed.
- L5 Footer: "Refresh" bottom left; "Close" and "Smelt and refine now" bottom right, the run is the single
  primary (Done-style) button.
- L6 Smiths as a row of selectable cards above (name, stamina now -> after with a fill bar, counts), plan panel
  left (large, scrolls), "Effect on materials" (whole party) and "Protected stacks" stacked in a right sidebar.
- L7 The charcoal refine that only feeds the smelts (reason "Charcoal needed for the smelts") is shown inside the
  Smelting group as a visibly subordinate preparation step: indented, prefixed "Prepares charcoal:" (or the
  reason shown as "prepares charcoal for smelting"), so it does not read as misfiled. Display only.

### S - Smelting share slider (owner question: "why may smelting only take 50%?")

- S1 The header sentence "smelting may use up to N% of each smith's stamina" is replaced by an inline slider
  "Smelting first: N% of stamina" (0-100, step 5, value shown next to it, principle 4), in the window's context
  line under the title.
- S2 The slider writes the same setting as MCM's "Smelt Stamina Share": `SmithingSuiteMcmSettings.Instance` (and
  `SmithingSuiteConfig` through `Apply()`), saved with `BaseSettingsProvider.Instance?.SaveSettings(settings)`
  [V-BIN, MCMv5.dll: writes the json2 file, then raises SAVE_TRIGGERED] so it persists across restarts; MCM reads
  the same `Instance` object, so its screen shows the new value. MCM is a hard dependency (`SubModule.xml`), but
  `Instance` can still be null before registration: then only `SmithingSuiteConfig` changes (session), logged.
  The save runs when the slider is released or the window closes, not on every drag step.
  Slider widget: `SliderWidget` with `ValueInt`/`MinValueInt`/`MaxValueInt`, `IsDiscrete`, brushes
  `SPClan.Slider.Canvas/Fill/Frame/Handle` [V-BIN, SandBox `Clan.xml`] as in CompanionSuite's allowance panel.
- S3 Changing the value re-plans live (same path as "Refresh"); exclusions stay.
- S4 Hint (EN + DE): "Each smith first spends up to N% of their stamina on smelting, then refines. Stamina left
  after refining goes to more smelting. 0 turns smelting off. Same setting as in the mod options."

### T - Safeguard: sprite and brush names exist

- T1 New xUnit test: every `Sprite="..."` and `Brush="..."` (and other sprite-name attributes used) in
  `src/UI/Prefabs/*.xml` resolves to a sprite or brush declared in the game's `Modules/*/GUI` data (or in the
  mod's own files). Reason: Gauntlet draws nothing, silently, for an unknown name (CompanionSuite's
  "BlankWhiteSquare9" bug). Sources [V-BIN]: `<SpritePart><Name>` in `Modules/{Native,SandBox,NavalDLC}/GUI/
  *SpriteData.xml`, `<Brush Name>` in `Modules/*/GUI/Brushes/*.xml`; the mod has no own sprites or brushes.
  The game path: env `BANNERLORD_PATH`, else the same fixed Steam paths as `src/Directory.Build.props`; without
  a game install the test is skipped (a `FactAttribute` subclass that sets `Skip`; xUnit v2 has no dynamic skip),
  never passed.

Every new text is EN + DE (`LocalizationPlaceholderTests`).

## Acceptance criteria

- [x] AC-E1 Town menu holds exactly one `smithingsuite_` option, `smithingsuite_auto`, shown, directly after
  `town_smithy`; `smithingsuite_overview` and `smithingsuite_town` absent (HealthScenario + live-menu check);
  screenshot `town-menu` (before: rig job 20261215-144001-92dc).
  Done: HealthScenario `menu.*` + live-menu checks green (rig jobs 20261215-221451-8185, 20261216-003823-53c0); screenshot `smithing.auto-run__town-menu` (the overview scenario takes no menu shot since the rig copies at most 20 shots).
- [x] AC-A1 One click on `smithingsuite_auto` (through `RunMenuOptionConsequence` after the condition holds and
  the option is enabled) runs the plan: the party roster changes as the preview predicted, a summary chat line
  is shown (captured), screenshot `auto-run`. A stack excluded in the window beforehand is still in the roster.
  Done: `smithing.auto-run` green (rig jobs 20261215-221451-8185, 20261216-003823-53c0), checks `auto.stock-as-predicted`, left-out stack kept; screenshot `auto-run`.
- [x] AC-E2 Crafting screen shows the button in all three modes without covering vanilla controls - widget-tree
  check (button found, visible) per mode, screenshots `crafting-smelting`, `crafting-forge`, `crafting-refine`.
  Done: widget-tree checks per mode green (rig jobs 20261215-221451-8185, 20261216-003823-53c0); screenshots `crafting-smelting/forge/refine`.
- [x] AC-E3 A real widget click (`ButtonWidget.HandleClick` on `SmithingSuiteOverviewButton`, which fires the
  bound `Command.Click`) opens the overview on top of the crafting screen; screenshot `overview-from-crafting`.
  Done: real click via `CraftingEntry.Press` green (rig jobs 20261215-221451-8185, 20261216-003823-53c0); the identical shot `overview-from-crafting` was dropped for the 20-shot cap, `overview-filled` shows the same moment.
- [x] AC-E4 Esc and Close close only the overview: afterwards the top screen is the crafting screen and the game
  state is still `CraftingState`.
  Done: `e4-*` checks green (rig jobs 20261215-221451-8185, 20261216-003823-53c0); focus may sit on the crafting SceneLayer, a normal vanilla state.
- [x] AC-E5 After "Smelt and refine now" and close, the crafting VM shows the new stock and stamina: every
  `PlayerCurrentMaterials` amount equals the party roster count and every hero entry's stamina equals the
  campaign value; the smelting list no longer holds the smelted stack; at least one value changed.
  Done: `refresh.*` checks green (rig jobs 20261215-221451-8185, 20261216-003823-53c0), incl. `refresh.stack-gone` with a fully smelted 3-item stack.
- [x] AC-E6 Craft gate: unit test for the gate helper's three outcomes (allowed, denied with text, no settlement).
  Done: `SmithyAccessTests` (allowed, denied with text, hidden, no settlement).
- [x] AC-E7 No UIExtenderEx: the widened log line exists in code and the chat-line path is covered by a unit
  test of the message selection (the rig always has UIExtenderEx).
  Done: `UiExtenderNotice.Select` tests + string-file equality test.
- [x] AC-L1 Layout per the chosen variant; screenshots `overview-filled`, `overview-left-out`, `overview-empty`
  (and a German run once, principle 7); `design-reviewer` PASS against PRINZIPIEN.md.
  Done: layout B shots in rig job 20261216-003823-53c0 (EN + DE); design-reviewer FAIL in pass 1 (F1-F5 fixed in
  cb1fc80/13b9209), PASS in pass 2 for the overview. The advisor popup findings N1/N2 predate this slice (polish pass).
- [x] AC-L2 Protected stacks collapsed by default, count visible, Show/Hide inside its header (widget check).
  Done: blocked-panel widget checks green (rig jobs 20261215-221451-8185, 20261216-003823-53c0).
- [x] AC-L3 The charcoal preparation row in the Smelting group is indented and labelled (screenshot).
  Done: `prep.flagged`, `prep.indented` green (rig jobs 20261215-221451-8185, 20261216-003823-53c0); screenshot `overview-filled`.
- [x] AC-S1 Moving the slider (setting the bound VM value) changes the plan (stamina/counts differ) and the MCM
  instance value; screenshot `overview-slider`. Unit test for the hint/label text.
  Done: `slider.*` checks green (rig jobs 20261215-221451-8185, 20261216-003823-53c0); shots `slider-min/mid/max` (+ `-de`); geometry checks `slider.geometry-*` after the maintainer's -5 % finding (SliderWidget 338 px like vanilla); `SliderTextTests` (it caught a stale hint fallback).
- [x] AC-T1 Sprite/brush name test exists and is green on this machine; a deliberately wrong name fails it
  (shown once in the report).
  Done: `PrefabAssetNameTests` green; a deliberate `Popup.Cancel.Button.NineGridX` failed it with "not found" (2026-12-15), restored.
- [x] AC-9 SM suite green (all scenarios), unit tests green.
  Done: SM suite 10/10 (rig jobs 20261215-221451-8185, 20261216-003823-53c0), 274 unit tests green.

## Implementation steps

0. Sprite/brush name test (T) first, so every later prefab change is checked.
1. Replace the town option (E1) and add the session exclusion store; update HealthScenario and add the one-click
   check (AC-A1).
2. Mixin + prefab insert + gate helper + hint texts (E2-E4); move OverviewWindowScenario's entry from the town
   menu to: enter town, open crafting, find and click the button.
3. Refresh after run (E6) + scenario checks AC-E4/AC-E5; widened UIExtenderEx message (E7).
4. Layout B (L) and the slider (S); design-reviewer; German screenshot run.
5. README, CHANGELOG, tests/InGame/README, Slice 9 spec note that AC4 is superseded.

## Risks

- R1 Pushing a ScreenBase over a GameState screen: if the crafting screen loses its scene or input after the pop,
  fall back to the layer host (E5) with Esc handled by our layer before the crafting screen sees it.
- R2 `UpdateAll` is private and may change in a game update: one reflection lookup, logged failure, no throw.
- R3 Button position across resolutions: anchored to the bottom-left corner like `CharacterSelection`.

## Status

Draft 2026-12-15, revised with the owner's one-click entry, layout B and the slider. Implemented and rig-proven 2026-12-15 (rig jobs 20261215-221451-8185, 20261216-003823-53c0).
