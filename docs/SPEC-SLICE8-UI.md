# Smithing Suite - Slice 8: Smithy overview window and advisor bundle

Follow-up spec to `SPEC-SLICE7.md` (its "Phase 2 spec"). Target: Bannerlord v1.5.7 with War Sails.
Two independent parts: **Part 1** a "Smithy overview" Gauntlet window with plan-then-execute,
**Part 2** four fixes to the crafting-screen weapon design advisor.

> **Superseded (2026-12-23):** the advisor panel, its trigger and its Apply button described here are gone. Two buttons under
> Undo/Redo replace them (`src/UI/Prefabs/AdvisorButtons.xml`); one click searches and sets the design.

> **Gate G0 - blocks all in-game work on Part 2.** The advisor popup (`src/UI/Prefabs/AdvisorPopup.xml`,
> inserted by UIExtenderEx into vanilla `Crafting.xml`) has **never been confirmed on screen**
> (`README.md` line 60, `CHANGELOG.md` lines 28 and 48). The owner was asked for a screenshot.
> G0 passes when one screenshot of the crafting screen shows the advisor trigger button, the open popup
> and a suggestion text after "Suggest best". No Part 2 UI work (the Apply button, any prefab edit)
> starts before G0. If G0 fails, see "If G0 fails" below. Part 1 does **not** reuse the popup.

> **UI quality bar (owner, 2026-12-14, all mods).** In-game surfaces must reach Workshop level: a
> polished Gauntlet surface in the vanilla look (vanilla brushes, fonts, frames, spacing), not a
> plain popup. The references are kept locally and never committed. The binding guide
> (`Modding/docs/design/PRINZIPIEN.md`) and the rig's screenshot-proof concept come from a separate
> UI-foundation work stream [OPEN O8 - not written yet; adopt both before UI implementation starts and
> re-check every layout decision against them]. Consequences here:
> - Part 1 is a full Gauntlet screen to that bar, not a debug table.
> - Part 2 upgrades the advisor from the plain inserted popup to a polished panel in the vanilla
>   crafting look (D12). The four functional fixes (a)-(d) are unchanged.
> - Every gate (G0, G1) and every in-game UI acceptance criterion is met only by a **screenshot**.

Legend (as in `SPEC.md`): **[V-BIN]** confirmed in decompiled v1.5.7 output (`ilspycmd`, 2026-12-14)
or in a shipped game file, **[V-SRC]** proven by this repo's source / a compiling sibling repo,
**[A]** assumption, **[OPEN]** must be confirmed before the step that depends on it.

## Problem

Part 1 - no way to see what a run will do before it does it:

1. The only trigger is the town option "Smelt and refine at the smithy". One click plans and executes
   SMELT and REFINE (Slice 7: plus REST SMELT) in one go (`SmithingRun.Execute`). The player learns
   what happened from one chat line per hero, never what was planned, why a smith was chosen, which
   stacks were protected, or what the material stock will look like afterwards.
2. Slice 7 records exactly that information (`SmeltRoutingReason`, `RefineRoutingReason`, charcoal
   refines for smelting, `SmeltBlockReason` per stack) but only the log shows it.

Part 2 - the advisor is less honest and less useful than it looks:

3. (a) Suggested pieces are rendered by **id** (`AdvisorTextRenderer.RenderPiece`, `{PIECE_ID}`,
   around line 261), e.g. `Blade sword_blade_7_t4 @110%`.
4. (b) The player has to re-click the suggested design by hand; there is no "Apply".
5. (c) Scale steps are `{80, 90, 100, 110, 120}` (`AdvisorSearchPolicy.ScaleSteps`, line 23). Vanilla's
   slider only allows 90-110 % (see Context), so 80 and 120 suggest designs the player cannot build.
6. (d) The difficulty cap is fake: the mixin passes `vm.MaxDifficulty` (line 481), which vanilla sets to
   the constant 300 - the bar maximum, not the smith's skill. Every design is "legal".

## Context

### Run trigger and engine-free layer (this repo)

- Town option `smithingsuite_town` is added on `OnAfterSessionLaunched`, placed right after vanilla
  `town_smithy` by lookup, gated by `SettlementAccessModel ... SettlementAction.Craft`; its consequence
  bridges MCM, opens a log run, calls `SmithingRun.Execute(connector, smeltSharePercent, trace)` and
  reports one line per hero (`src/Integration/SmithingBehavior.cs`) [V-SRC].
- `SmithingRun` plans and executes phase by phase; REFINE plans against a **fresh live** snapshot taken
  after SMELT executed (`RunRefinePhase` calls `connector.GetSmiths()` / `GetMaterialStock()`) [V-SRC].
  There is no way to obtain a full plan without executing it.
- `ISmithingConnector`: `GetSmiths`, `GetSmeltCandidates`, `ExecuteSmelt`, `GetMaterialStock`,
  `ExecuteRefine`, `Report` [V-SRC]. `SmeltCandidate` carries no material output vector [V-SRC]
  (Slice 7 adds only `CharcoalDelta` and `StackKey`).
- Slice 7 types (`RefineRoutingReason`, `SmeltBlockReason`, `SmeltGuard`, `SmeltPlan.CharcoalActions`,
  REST SMELT phase) are specified but not yet in `src/Logic` on 2026-12-14 (in progress). This spec
  binds to the names in `SPEC-SLICE7.md` [A]; a rename there is a rename here.
- `GetSmeltingOutputForItem(ItemObject item)` takes **no hero** [V-BIN] - a stack's smelt output is
  hero-independent, so it can be captured once per candidate and simulated.

### Gauntlet screen pattern (CompanionManagementSuite, commit `f4bfdc8`)

- `RosterGauntletScreen : ScreenBase`; `Open()` guards `Campaign.Current` and
  `ScreenManager.TopScreen is RosterGauntletScreen`, then `ScreenManager.PushScreen`.
  `OnInitialize`: `new GauntletLayer("GauntletLayer", 4000, false)`, `LoadMovie("<prefab>", vm)`,
  `RegisterHotKeyCategory(GenericPanelGameKeyCategory)` (needed for Esc), `SetInputRestrictions`,
  `IsFocusLayer`, `TrySetFocus`. `OnFrameTick` closes on `IsHotKeyReleased("Exit")`; `OnFinalize`
  removes the layer and finalizes the VM. Opened by a polled Alt+A hotkey on the map [V-SRC in CMS].
- Signatures exist in v1.5.7: `GauntletLayer(string name, int localOrder, bool shouldClear = false)`,
  `GauntletLayer.LoadMovie(string, ViewModel)`, `ScreenManager.PushScreen/PopScreen/TopScreen` [V-BIN].
- The CMS commit message itself says rendering "can only be confirmed in game"; no later CMS commit
  confirms it. **The pattern is compile-proven, not render-proven** [OPEN O2].
- SmithingSuite does not reference `TaleWorlds.GauntletUI`, `.GauntletUI.Data`, `.Engine.GauntletUI`,
  `.ScreenSystem`, `.TwoDimension` yet, and copies its two prefabs by explicit name to
  `GUI\Prefabs` (`SmithingSuite.csproj` line 167) [V-SRC].

### Advisor - vanilla facts

- `CraftingPiece.Name` is a public `TextObject` [V-BIN]. `BuildCatalogue` already holds the
  `CraftingPiece` when it creates each `DesignPiece(StringId, type, tier, scale)` [V-SRC].
- **Scale range.** `CraftingPieceGrid.xml` (SandBox GUI): `SliderWidget ... MaxValueInt="10"
  MinValueInt="-10" ValueInt="*SizeBinding"` bound to `ActivePieceSize`; `WeaponDesignVM.BladeSize`
  (etc.) setter calls `_crafting.ScaleThePiece(type, 100 + value)` [V-BIN]. So the player can set
  90..110 % in steps of 1. `Crafting.GetRandomPieceOfType(.., randomScale)` uses `90 + rand * 20` [V-BIN].
  `WeaponDesignElement.SetScale(int)` itself does not clamp [V-BIN]. The doc comment in
  `AdvisorSearchPolicy` ("vanilla never exposes a scale slider") is therefore wrong.
- **Difficulty.** `WeaponDesignVM`: `MAX_SKILL_LEVEL = 300`, constructor sets `MaxDifficulty = 300`;
  `CurrentHeroCraftingSkill` (public int) = current crafting hero's `GetSkillValue(Crafting)`,
  refreshed when the smith changes [V-BIN]. `CraftingVM.CurrentCraftingHero` is public [V-BIN].
- `DefaultSmithingModel.CalculateWeaponDesignDifficulty` = round(weighted mean of `PieceTier * 50`,
  weights blade 100 / guard 20 / handle 60 / pommel 20); **scale does not affect difficulty** [V-BIN].
- `DefaultSmithingModel.GetModifierQualityProbabilities(design, hero)` is **private** [V-BIN]. Input
  `x = clamp(-difficulty + SmithingLevel bonus, -300, 300)`, then sigmoid weights per quality
  (Common centred at x=25, Fine 40, Masterwork 70, Legendary 115), then perk shifts
  (ExperiencedSmith, MasterSmith, LegendarySmith) [V-BIN].
- `DefaultSkillEffects.SmithingLevel`: "Max difficulty of weapon that can be smithed without penalty:
  {a0}", Crafting, 1.0 per point, `Add` [V-BIN]. That `GetSkillEffectValue(skill) == skill` is [A] (O4).
- Vanilla never blocks crafting by difficulty: `CraftingVM.RefreshEnableMainAction` checks only energy
  and materials [V-BIN]. Difficulty above skill is a quality penalty, not a wall.
- **Applying a design.** `WeaponDesignVM.SwitchToPiece(WeaponDesignElement)` is public; it calls
  `OnSetItemPiece`, whose `Crafting.SwitchToPiece` resets the new piece to 100 % and whose size setter
  does not rescale (`_updatePiece` is false at that moment). Vanilla's own `internal SetDesignManually`
  (history popup) therefore calls `OnSetItemPiece` **and then** `_crafting.ScaleThePiece(type, scale)`
  per piece, then `RefreshDifficulty` and `_onRefresh` [V-BIN]. `Crafting.UpdateHistory()` and
  `WeaponDesignVM.RefreshItem()` are public; history entries copy scales, and `ExecuteUndo` restores
  pieces and sliders from them [V-BIN]. Nothing is spent until the final Craft click [V-BIN].

## Approach + architecture

### Part 1A - Logic: plan/execute split (engine-free, `src/Logic`)

Minimal change: the **same planners** produce a full preview against **simulated** state; execution
replays the preview. No planner logic is duplicated.

- `SmeltCandidate.Output` (new, `int[9]`, material ordinals as `MaterialStock`): filled by the connector
  from `GetSmeltingOutputForItem` (Slice 7's `CharcoalDelta` becomes `Output[8]`).
- `RunState` (new): an immutable `{smiths, candidates, stock}` value with
  `Apply(SmeltAction)`, `Apply(RefineAction)` returning the next state (stamina minus the smith's cost,
  stack count minus 1, stock plus output / formula delta). Reuses `MaterialStock.Apply` and
  `SmithSnapshot.WithStaminaBudget`.
- `RunPreview` (new, immutable): `Smelt`, `Refine`, `Rest` phase plans (Slice 7 types, including
  charcoal refines), `Before` and `After` `RunState`, the block list (`candidate + SmeltBlockReason`),
  the smelt share used, and `Fingerprint`.
- `RunFingerprint` (new): a stable string over hero id + stamina, stack key + count + lock, and the 9
  material counts of a live `RunState`. Pure, unit-tested.
- `SmithingRun.Preview(connector, smeltSharePercent, trace)`: reads live state once, runs
  `SmeltPlanner` on the budgeted state, applies the plan to get the post-smelt state, runs
  `RefinePlanner` on it, applies, runs the REST `SmeltPlanner` on the result. Calls no `Execute*`.
- `SmithingRun.Execute(connector, preview, trace) -> RunOutcome`: re-reads live state; if its
  fingerprint differs from `preview.Fingerprint`, returns `RunOutcome.Stale` and executes nothing
  (D4). Otherwise executes the preview's actions in order (charcoal refines, smelts, refines, rest
  smelts). The existing connector re-checks (stamina, charcoal) stay the last line of defence; a
  `false` is counted as skipped, as today.
- The existing one-click path becomes `Execute(connector, Preview(...), trace)` - one code path, so
  the window cannot show a plan the menu option would not run.

### Part 1B - Presentation and UI

- `src/Logic/OverviewPresentation.cs` (engine-free, like `AdvisorPresentation`): maps a `RunPreview` to
  rows - per smith `{name, staminaNow, staminaMax, staminaAfter, actions[]}`, per action
  `{phase, verbKey, itemOrFormula, reasonKey}`, materials `{ordinal, before, after}`, blocked
  `{stackName, count, reasonKey}`. Reason keys come straight from the three enums plus
  `CharcoalForSmelting`. Unit-tested.
- `src/UI/Overview/SmithyOverviewScreen.cs` - CMS pattern 1:1 (push, focus layer, Esc, finalize).
- `src/UI/Overview/SmithyOverviewVM.cs`, `SmithRowVM.cs`, `ActionRowVM.cs`, `MaterialRowVM.cs`,
  `BlockedStackRowVM.cs` - `ViewModel`s with `[DataSourceProperty]`, text via `TextObject` (reason
  words rendered like `AdvisorTextRenderer`).
- `src/UI/Prefabs/SmithingSuiteOverview.xml` - added to the csproj copy list; csproj gets the five
  Gauntlet references from CMS.
- Layout, plain vanilla widgets/brushes: header (settlement, smelt share); left a smith list (name,
  stamina `now / max -> after`, counts); right the selected smith's actions grouped by phase with the
  reason; bottom a 9-row material table (before, after, delta) and a collapsible block list; buttons
  **Execute** (disabled with hint when the plan is empty), **Re-plan**, **Close**.
- Execute: calls `SmithingRun.Execute`. `Stale` -> rebuild the preview, show "The situation changed -
  review the new plan", execute nothing. Success -> post the per-hero lines as today, rebuild the
  preview in place (D5).
- `SmithingBehavior`: second town option `smithingsuite_overview` ("Plan smithing...") directly after
  `smithingsuite_town`, same Craft gate (D1).

### Part 2 - advisor bundle (`src/Advisor`, `src/UI`)

- (a) `DesignPiece.DisplayName` (new, string) set in `BuildCatalogue` from `piece.Name.ToString()`;
  `SuggestionPiece.DisplayName` copied by `DescribeSuggestion`; `RenderPiece` uses it, falling back to
  the id when empty. Engine-free, unit-tested fallback.
- (b) `ExecuteApplySuggestion` on the mixin plus an **Apply** button in `AdvisorPopup.xml`. Keeps the last
  legal `DesignCandidate`; enabled only when one exists, its template equals
  `vm.CurrentCraftedWeaponTemplateId`, and it differs from the current design. Mirrors vanilla
  `SetDesignManually` with public API: per piece `vm.SwitchToPiece(element)` then
  `crafting.ScaleThePiece(type, scale)` (scale clamped 90..110), then `vm.RefreshItem()` and one
  `crafting.UpdateHistory()` so a single vanilla Undo reverts it. Fail-safe like the other entry points.
- (c) `AdvisorSearchPolicy.ScaleSteps = { 90, 95, 100, 105, 110 }`; fix the doc comment with the
  verified slider range.
- (d) `OptimizerOptions.MaxDifficulty` = `vm.CurrentHeroCraftingSkill` (the smith selected in the
  crafting screen) instead of `vm.MaxDifficulty`. The suggestion text shows "difficulty D / skill S".
  If no design (including the current one) is within skill, a new `AdvisorSuggestionKey.NoDesignWithinSkill`
  says so. The cached "design unchanged" check also keys on the skill, so switching smith re-searches.
  Superseded 2026-12-22 (T-0751): instead of that refusal the advisor offers the best design at the lowest
  difficulty reached above the skill and the text names the needed skill.

### If G0 fails

1. Diagnose first, no redesign: the mixin logs "popup opened" once; check UIExtenderEx's prefab patch
   messages and whether the trigger button itself renders. A small prefab error is fixed in place.
2. If the inserted popup cannot be made to render: move the advisor panel into its own
   `GauntletLayer` built with Part 1's infrastructure - either a layer added on top of the crafting
   screen (`ScreenManager.TopScreen.AddLayer`) [OPEN O6] or a pushed `ScreenBase` opened from the
   trigger button. If the trigger button does not render either, the entry point needs a hotkey.
   This becomes a separate spec step; (a), (c), (d) do not depend on rendering and may land before.
3. Part 1 is unaffected, but its own render proof is G1 (below), because the CMS pattern is unproven too.

## Decisions

- **D1 Where the overview opens.**
  (a) **Recommended:** a second town option "Plan smithing..." right after the existing one; the
  one-click option stays as the fast path. Same anchor/gate code already proven in game (SM-1..3).
  (b) Replace the one-click option's consequence with the window - one more click for routine runs.
  (c) Hotkey (CMS Alt+A style) - needs its own settlement/Craft gating, vanilla letter collisions
  (CMS note), and is invisible to new players. (d) Button in the crafting screen via UIExtenderEx -
  in-context, but `CraftingVM` caches materials and the smelt list, so executing a party-wide plan
  underneath leaves the vanilla screen stale, and it rides on the same unproven prefab mechanism as
  G0. Revisit (d) after G0 + G1.
- **D2 UI technology for the overview.**
  (a) **Recommended:** own Gauntlet screen (CMS pattern) - full control of layout, own lifecycle,
  isolated from vanilla prefab changes, matches the owner's "panels per entity" direction.
  (b) Extend the vanilla crafting screen with UIExtenderEx (a fourth tab next to Smelting/Refinement,
  `CraftingVM` mixin): vanilla look and the player is already there; but `Crafting.xml` is large and
  XPath anchors are brittle across versions, the screen is per-current-hero while the plan is
  party-wide, stale-VM refresh after Execute is unsolved [OPEN], and the mechanism is the one G0 has
  not proven. Honest weighing: (b) would be better UX if G0 passes and a refresh hook exists; (a) is
  the lower-risk first step and reusable for Part 2's fallback.
  (c) Vanilla inquiry text popup - renders for sure, but no tables; rejected by the owner's request.
- **D3 Plan/execute semantics.**
  (a) **Recommended:** one full preview with simulated SMELT -> REFINE -> REST; Execute replays it
  exactly ("runs exactly the shown plan"). (b) Preview SMELT only, re-plan later phases live (today's
  behaviour) - the window would show a plan it does not run. (c) Show simulated, execute live re-plans -
  same honesty problem. Cost of (a): simulation must match the game; covered by AC3 + AC12.
- **D4 State changed between preview and Execute.** (a) **Recommended:** fingerprint mismatch -> re-plan,
  show it, execute nothing; the player clicks again. (b) Silently execute the new plan - not what was
  shown. (c) Execute the old plan and rely on connector guards - partial, confusing outcome.
- **D5 After Execute.** (a) **Recommended:** stay open, post the usual per-hero lines, show the refreshed
  preview (usually only leftovers). (b) Close the window - loses the after-view.
- **D6 Piece names.** (a) **Recommended:** carry `DisplayName` from the catalogue (already holds the
  `CraftingPiece`; testable fallback). (b) Look names up at render time via `MBObjectManager` - extra
  engine lookup in the renderer.
- **D7 Apply mechanics.** (a) **Recommended:** public `SwitchToPiece` + `Crafting.ScaleThePiece` +
  `RefreshItem` + `UpdateHistory`, mirroring vanilla's own sequence. (b) Reflection on `internal
  SetDesignManually` - exact vanilla path but it also re-runs `RefreshWeaponDesignMode` and breaks
  silently on a rename. (c) Setting `BladeSize` etc. - only rescales, cannot switch pieces.
- **D8 Apply needs no confirmation.** Reversible (vanilla Undo, nothing spent until Craft), so per the
  workspace rule no confirm dialog. Alternative: a confirm inquiry - friction for a free action.
- **D9 Scale steps.** (a) **Recommended:** `{90, 95, 100, 105, 110}` - all buildable, same step count as
  today so the evaluation budget behaves the same. (b) Every integer 90..110 (21 steps) - 4x the
  evaluations per sweep for sub-millimetre gains. (c) `{90, 100, 110}` - cheaper, coarser.
- **D10 Honest difficulty.** (a) **Recommended:** hard cap = the selected smith's Crafting skill,
  vanilla's own "without penalty" threshold; shown as "D / S". (b) Soft: port the (private) quality
  odds into the engine-free layer and score by expected quality - more truthful for players who
  accept a penalty, but a re-port on every game update and needs perk state; possible follow-up.
  (c) No cap, display only - keeps suggesting designs that craft as Poor/Inferior.
- **D11 Order.** Part 1 and Part 2 are independent sub-slices (8a, 8b). 8a starts now; 8b's engine-free
  steps (c, d, a) may start now; 8b's Apply button waits for G0.
- **D12 Advisor surface under the new UI bar.**
  (a) **Recommended:** keep the in-context entry (trigger button in the crafting screen) but render the
  advisor as a polished panel in the vanilla crafting look - vanilla brushes and frames, piece names
  with tier, the score axes as bars, "difficulty D / skill S", Apply and Close. If G0 shows the
  inserted popup renders, restyle that prefab; if not, build the panel as its own `GauntletLayer`
  (the "If G0 fails" route), sharing styles with Part 1.
  (b) Move the advisor into the Part 1 window as a tab - one place for smithing, but it loses the
  live link to the design being edited, which is the advisor's whole point.
  (c) Keep the plain popup - rejected by the owner's UI bar.

- **D13 One bounded retry after a refusal (one-click path).** Replaying the preview exactly (D3)
  means a refused action (engine drift, modded item) leaves stamina unused. The one-click option
  therefore re-previews from live state once if anything was refused, and executes that plan; a
  deterministic refusal repeats harmlessly because it spends nothing. `RunOutcome` counts planned,
  executed and refused actions. The window path shows the refusal instead of retrying silently.
  Adopted per standing approval (code review, 2026-12-15).
- **D14 Execute asks a vanilla confirm (PRINZIPIEN section 4).** Smelting is irreversible, so Execute shows
  an inquiry ("Smelt N items and refine M times? Smelting cannot be undone."); Yes executes, No does
  nothing. The stale check (D4) still runs at execution, not when the dialog opens. Adopted per standing
  approval 2026-12-15 (code review W4).
- **Known deviation (accepted): per-hero chat lines.** After Execute the window still posts one chat line per
  hero (D5), which PRINZIPIEN section 8 would not do for a window that already shows the result. Kept so the
  one-click path and the window report the same way.
- **Known deviation (accepted):** the simulation does not update `TemplateHasUnopenedParts` after a
  smelt opens a part, so the REST pass may route a research item to a CuriousSmelter on a stale flag.
  Efficiency only; cost and guards are unaffected.

**Preamble added 2026-12-14** (UI quality bar). D1-D11 were written before it; D2 (a), own Gauntlet
screen, already matches it. Re-check D1-D12 against the design guide once O8 is delivered.

## Scope

**In:** Part 1A-1B, Part 2 (a)-(d), unit tests, trace lines for preview/stale, English strings,
in-game scenario SM-6 (stale plan), README / CHANGELOG, gates G0 and G1.

**Out:** editing a plan by hand (the window is read-only plus Execute); a hotkey; crafting-screen
entry (D1 d); material-cost check of the suggested design (`GetSmithingCostsForWeaponDesign`) and
order-mode difficulty; the expected-quality model (D10 b); German translation; gamepad polish;
any MCM change (none needed).

## Acceptance criteria

Unit (engine-free, fake connector):
- [x] AC1 `Preview` calls no `Execute*`; calling it twice on unchanged state yields equal previews.
- [x] AC2 `Execute(preview)` on unchanged state calls the connector in exactly the preview's order with
      the preview's hero, stack key and formula index.
- [x] AC3 With a fake that applies actions using the declared outputs/costs, the live state after
      `Execute` equals `preview.After` (stamina per smith, stack counts, 9 materials).
- [x] AC4 The fingerprint changes on any change of stamina, stack count, lock or material count; with a
      changed state `Execute` returns `Stale` and executes nothing.
- [x] AC5 The one-click path produces the same calls as before for the Slice 7 test fixtures
      (`SmithingRunTests` green, adapted where signatures changed).
- [x] AC6 Every blocked stack appears in the block list with its reason and never in an action.
- [x] AC7 `OverviewPresentation`: per-smith `staminaAfter = now - sum(costs)`; every action carries the
      reason key from its source enum; charcoal refines carry `CharcoalForSmelting`.
- [x] AC8 Every scale in `ScaleSteps` and in any optimizer result lies in 90..110.
- [x] AC9 With `MaxDifficulty = skill`, no result exceeds it; if nothing fits, the key is
      `NoDesignWithinSkill`.
- [x] AC10 Suggestion pieces carry display names; an empty name falls back to the id.

In-game (test rig / owner):
- [x] G1 Screenshot: a minimal overview (title, one text, Close) opens from the town option and Esc closes it.
- [x] AC11 Full overview renders all sections on the test save; closing executes nothing.
- [x] AC12 Execute: the log's executed actions equal the previewed ones, and the logged live stock after
      the run equals `preview.After` (SM-4 save with wood, charcoal 0).
- [x] AC13 SM-6: the scenario changes inventory between `Preview` and `Execute` -> nothing executed,
      re-plan shown/logged.
- [x] G0 Screenshot: advisor popup renders (precondition for AC14-AC15).
- [x] AC14 Advisor shows real piece names and "difficulty D / skill S"; switching smith changes S and
      re-searches. (Names and "difficulty / skill" proven on the rig; the smith switch is proven at
      planner level only, the test save has one smith.)
- [x] AC15 Apply sets pieces and slider scales to the suggestion, spends nothing, and one Undo restores
      the previous design; with the mixin failing the vanilla screen still works (SPEC-SLICE4-5 AC15).

## Implementation steps

| # | Step | Depends on | Verify |
|---|------|-----------|--------|
| 1 | `SmeltCandidate.Output` + connector fill | Slice 7 merged | unit + build |
| 2 | `RunState`, `RunPreview`, `RunFingerprint`, `Preview`, `Execute(preview)`; one-click path rewired | 1 | AC1-AC6 |
| 3 | `OverviewPresentation` | 2 | AC7 |
| 4 | csproj refs, `SmithyOverviewScreen`, minimal prefab, town option | - (parallel to 2) | G1 |
| 5 | Full VMs + prefab, Execute/Re-plan wiring, strings | 3, G1 | AC11-AC12 |
| 6 | SM-6 scenario, README/CHANGELOG | 5 | AC13 |
| 7 | Scale steps + doc fix | - | AC8 |
| 8 | Difficulty cap from skill, `NoDesignWithinSkill`, text | - | AC9 |
| 9 | Piece display names | - | AC10 |
| 10 | Apply button (prefab + mixin) | G0, 7-9 | AC14-AC15 |

Steps 7-9 change no prefab and may land before G0; their in-game acceptance (AC14) waits for G0.

## Risks

- **Rendering unproven twice:** the advisor popup (G0) and the CMS screen pattern (G1). Mitigation:
  gates, a deliberately small first prefab, fail-safe wrappers as in the mixin.
- **Simulation drift:** if a smelt/refine output or cost in the game differs from the snapshot (a perk
  read wrong, a modded item), the after-view lies and later actions get skipped. Mitigation: AC3/AC12,
  connector live re-checks stay, outcome counts skipped actions.
- **Slice 7 still moving:** type names may change while it is implemented; step 1 starts after merge.
- **Screen pushed from a game menu consequence** [OPEN O3]: time/menu state underneath (the CMS screen
  is opened from the map, not a menu).
- **Hard difficulty cap** can leave low-skill smiths with no suggestion; the honest message is the
  intended outcome, D10 (b) is the follow-up if the owner wants penalty-aware suggestions.
- **T-0739 (docked, non-modal advisor panel):** a suggestion is discarded as soon as the design moves away
  from it, so the Apply hint "made for another weapon type" (`ApplyHint_OtherTemplate`) is practically
  unreachable now; the planner's template check stays as a safety net.
- **Apply in order mode / template switch:** guarded by the template check; vanilla's history popup is
  the only path that changes template and is not mirrored.

## Open points

- **O1 (G0)** Advisor popup renders on screen - owner screenshot.
- **O2 (G1)** CMS `RosterGauntletScreen` pattern renders - proven by step 4.
- **O3** Pushing a `ScreenBase` from a town-menu consequence leaves the menu and time state intact.
- **O4** `SkillEffect.GetSkillEffectValue(skill) == skill` for `SmithingLevel` (not decompiled); affects
  only the wording "skill = no-penalty threshold", not the cap source.
- **O5** Gauntlet loads `GUI\Prefabs\SmithingSuiteOverview.xml` from the module folder by movie name
  (assumed from the csproj comment and the CMS copy target; not decompiled).
- **O6** (only if G0 fails) adding a `GauntletLayer` on top of the vanilla crafting screen without
  breaking its input focus.
- **O7** (only for D2 b) a public way to refresh `CraftingVM` after an external smelt/refine.
- **O8** Design guide `Modding/docs/design/PRINZIPIEN.md` and the rig screenshot-proof concept
  (from the UI-foundation work stream) - adopt before UI implementation.

## Status

- 2026-12-14: recommended options D1-D12 **adopted per standing approval** (owner's working model:
  owners adopt their own recommendations and record them). Not started.
- Still open before UI implementation: G1 (render proof of the Gauntlet screen pattern), O8 (design
  guide and rig screenshot proof). Part 2 in-game work additionally gated by G0 (advisor screenshot).
- 2026-12-15: code review of the overview window adopted and fixed (hints on parents that really receive
  hover, startup/re-plan failure handling, Execute confirm D14, prefab colour allowlist
  `tests/SmithingSuite.Tests/PrefabColourAllowlistTests.cs`, German strings complete, plurals). Open: the
  in-game look (screenshot proof) of the two-line status line and the German widths.
- 2026-12-15: rig job `20261215-075049-5835` (branch `feat/slice8-overview` 01c3a7e) 8/8 Passed. `smithing.overview-window` proves the window opens from code like the town option, the prefab loads (O5) with all 15 section/button widgets and 9 material rows, Execute is enabled/disabled with the plan, and closing executes nothing; `smithing.overview-stale` proves AC13 (stale -> 0 actions, state unchanged) and AC12 (14/14 executed in planned order, live stock == `preview.After`). Still open: G1/AC11 visual proof (screenshot, rig feature in progress), O3 (town-menu push), G0/AC14-AC15 and step 10.
- 2026-12-15: rig job `20261215-102736-f843` (8/8): G1 and AC11 proven by screenshot (`screens/smithing.overview-window__overview-filled.png`, `__overview-empty.png`, 1760x1440, all sections rendered, Execute greyed out with an empty plan). O3 proven: the window opens through the real town menu option `smithingsuite_overview` (town menu, condition true), and after closing the menu is still `town`, time mode unchanged (Stop), 0 s campaign time passed, the previous top screen and its focus are back. Still open: G0/AC14-AC15 and step 10.
- 2026-12-15: step 10 (Apply) built and G0/AC14/AC15 proven on the rig, job `20261215-123539-e90d` and, after the last review fixes (72adb96), job `20261215-124017-7a08` (9/9 each, scenario `smithing.advisor-apply`). G0: screenshot `screens/smithing.advisor-apply__advisor-popup.png` shows all five axes, the explanation with player-facing piece names and "difficulty 50 / skill 250", and Suggest/Context/Apply inside the frame (the first attempt, job `20261215-120414-efb7`, showed axis rows stretched to the body height; fixed by a fixed-height hover catcher, guarded by the check `popup.buttons-inside-frame`). AC15: Apply sets pieces and slider scales, spends no gold, material or stamina, and one vanilla Undo restores the previous design, also after Apply, Apply. A weapon class change (vanilla builds a new `Crafting`) followed by Suggest and Apply writes the new `Crafting` and leaves the old one untouched; fail-before was job `20261215-122539-aba1` (the advisor read the template id from `WeaponDesignVM.CurrentCraftedWeaponTemplateId`, which only `RefreshValues` updates). Apply is disabled with a reason hint when there is no suggestion, the weapon type or smith changed, the design already matches, the crafting screen or the Undo history cannot be read.
