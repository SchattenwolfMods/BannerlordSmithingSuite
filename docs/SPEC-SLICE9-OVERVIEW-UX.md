# Smithing Suite - Slice 9: a self-explaining Smithy overview, one menu entry

Follow-up to `SPEC-SLICE8-UI.md` Part 1 (the Smithy overview window). Target: Bannerlord v1.5.7 with
War Sails. Two parts in one slice, because both change the same window:
**Part A** make the overview explain itself and let the player leave weapon stacks out of the plan,
**Part B** (consolidation, owner-approved 2026-12-15, `T-0622` V1) drop the town option "Smelt and
refine at the smithy"; smelting and refining run only from the overview.

Legend as in `SPEC.md`: **[V-SRC]** proven by this repo's source, **[A]** assumption, **[OPEN]** must be
confirmed before the step that depends on it.

## Problem

The owner opened the deployed overview (main 924571f) and asked: "how can I plan? not intuitive".
His state: one smith at stamina 110/110, all materials 0 except Hardwood 1, no weapons. The window
showed `110 / 110 -> 110`, `0 smelt, 0 refine`, "This smith has nothing planned", the footer "Nothing to
do right now: nobody has the stamina and materials for smithing" and a greyed-out Execute.

1. Nothing says the plan is **made automatically** from the party inventory, nor what feeds it.
   [V-SRC: the only inputs are the MCM smelt share and value limit, `SmithingRunOptions.cs:17-26`; the
   window offers Re-plan, Execute, Close only.]
2. The empty state does not say **why**. The smith has full stamina, so "nobody has the stamina and
   materials" misleads. No code knows why nothing is planned [V-SRC: `RunPreview.IsEmpty` only,
   `RunPreview.cs:47-48`]; the facts to derive it are in the preview (`Before.Candidates`,
   `Before.Stock`, `Blocked`, each smith's stamina, energy costs and real refine formulas).
3. `110 / 110 -> 110` and "Re-plan" are not self-explanatory. The smelt row's reason "Nobody in the
   party has the fitting perk" reads like an error.
4. The owner expected to plan himself; today he cannot change the plan at all.
5. Three smithing entries in the town menu are too many: "Enter smithy" (vanilla), "Smelt and refine
   at the smithy" (one click, no window), "Plan smithing..." (rig job `20261215-125935-8deb`,
   screenshot `town-menu`: indices 12, 13, 14).

## Decisions (adopted per standing approval; spec review 2026-12-15 folded in)

**D1 - The plan stays automatic; the player can leave weapon stacks out.** Options weighed:

| Option | For | Against |
|---|---|---|
| (a) auto plan + on/off per weapon stack, applied as **planner exclusions** and re-planned (chosen) | one click per change; the planner keeps charcoal consistent; Execute and the stale check unchanged | freed stamina goes to other work (refining, other stacks) - shown at once |
| (b) filter the action list without re-planning | the rest of the plan never moves | breaks chains: a smelt without charcoal drives charcoal negative (vanilla `DoSmelting` does not check, `SmeltPlanner.cs:35-36`); charcoal is a pooled stock, not tied to a stack (`SmeltPlanner.cs:121-165`) |
| (c) quantity steppers per stack and recipe | finest control | many widgets, numbers the planner may not honour |
| (d) explanations only | smallest change | does not answer "how can I plan?" |

Only **weapon stacks** get a toggle in this slice: smelting destroys items and is the decision the
player cares about. Refine recipes get **no** toggle here: recipes are per smith and perk-gated, the
same charcoal recipe feeds both phases (`RefineRouting.CharcoalOptions`, `RefineRouting.cs:66-87`), and a
refine exclusion would starve chains. Follow-up ticket for recipe toggles if the owner asks again.

Semantics: a stack toggle covers the stack (`StackKey` = item id + modifier id,
`SmithingConnector.cs:154,431-441`) for all smiths and both smelt phases (SMELT and REST SMELT).
Charcoal refines are recomputed for the remaining smelts. Left-out stacks are listed in one **"Left
out"** section of the action list with their name, count and an unticked toggle; they come from the
VM's exclusion set, not from the plan. On Refresh, exclusions whose stack no longer exists are dropped.
Exclusions live only while the window is open: nothing is saved (`README.md` "Save safety"). The toggle
tooltip says that locking a stack in the inventory protects it permanently.

**D2 - Exclusions are a planning input, not an environment option.** `SmithingRun.Preview` gains an
optional `excludedStacks` argument (set, null = empty) and stores it on `RunPreview`. The filter runs
inside `PlanSmelts` (`SmithingRun.cs:245-259`), so both smelt phases honour it; `Before` and the
fingerprint stay unfiltered (`RunPreview.cs:61` - the fingerprint must keep matching the live state).
`Execute` replays the preview as today and does **not** compare exclusions (the plan already embodies
them; the VM re-plans on every toggle). `OverviewAction` gains `StackKey`, and `OverviewFormat.SameKind`
(`OverviewFormat.cs:71-77`) includes it, so two stacks of one item never fold into one row.

**D3 - "Why nothing?" is computed, never guessed.** New engine-free `PlanGapAnalyzer` (Logic, added to
`src/SmithingSuite.csproj` by hand; the test csproj takes `src\Logic\*.cs`). It runs only for a phase
with **zero** planned actions and returns ordered reason lines from preview data only. Per phase **all**
applicable reasons are collected in this order; a reason that depends on an earlier one is suppressed
(e.g. no cost reasons without a weapon). At most three lines in total.

Smelting (SMELT phase):
1. no smith in the party;
2. no weapon that can be smelted in the inventory (no candidate at all) - suppresses 3-6;
3. all N stacks protected (see Protected stacks) - suppresses 4-6;
4. all remaining stacks left out by the player - suppresses 5-6;
5. smelt share 0 % (Mod options) - suppresses 6;
6. charcoal: "Smelting uses C_need Charcoal per weapon. You have C; Charcoal is made from H_need Hardwood
   (you have H)" - counts from the item's smelt output and the cheapest charcoal formula of any smith; or
   budget: "Smelting may use P % of each smith's stamina; the best smith has B of it, one smelt needs S"
   where S includes the charcoal refine cost when charcoal must be made.

Refining (REFINE phase):
1. no smith in the party;
2. no smith has stamina for the cheapest refine (cost from the smith's formulas);
3. no recipe has its materials: name the **one** closest iron recipe whose inputs are raw (ore, wood,
   charcoal; charcoal producers themselves are skipped), smallest shortfall in input units, ties by
   output tier descending; a charcoal shortfall is expressed through the charcoal recipe, e.g. "Iron Ore
   + Charcoal -> Crude Iron needs 1 Iron Ore (you have 0) and 1 Charcoal (made from 2 Hardwood, you have 1)".

Fallback: if a phase is empty and no rule matched, the line "No reason found - see the log" and a log
line with the preview summary (tested). Stamina is never named when it is not the gap.

The owner's case gives: "Nothing to smelt: no weapon that can be smelted is in your inventory." and the
Refining line from rule 3 with the formula's real counts - no stamina line.

Placement: the reasons go to a dedicated reasons block above the buttons (the current `StatusLine`,
`SuggestedHeight="50"` at prefab :223, is enlarged to three lines), not under phase headers (headers
exist only for the selected smith's phases, `SmithyOverviewVM.cs:419-427`). The disabled-button tooltip
shows the first reason. The REST SMELT phase gets no reason line.

**D4 - Say what the window does.**
- A line under the title: "The plan is made automatically from your party's inventory and each smith's
  stamina. Untick a weapon to keep it; the freed stamina goes to other work."
- Tooltips on: the smith row ("Stamina now / maximum -> after this plan"), the share line ("Change in
  Mod Options > Smithing Suite > Production"), each toggle, Refresh.
- Renames: "Re-plan" -> **"Refresh"** (reads inventory and stamina again, executes nothing); "Execute
  plan" and the confirmation title -> **"Smelt and refine now"** (DE "Jetzt einschmelzen und veredeln").
- The smelt routing reason "Nobody in the party has the fitting perk" -> "Any smith - nobody has a
  smelting perk" (wording task from `T-0611`).
- Changed texts are edited in the EN and DE XML (the game reads the XML before the code fallback).
- The action list keeps its scroll position on a toggle if Gauntlet allows it; otherwise the jump to
  the top is accepted and noted.

**D5 - One menu entry (Part B).**
- Remove the town option `smithingsuite_town` and its consequence. Anchor "Plan smithing..." on vanilla
  `town_smithy` (today it anchors on `smithingsuite_town`, `SmithingBehavior.cs:91`; with that gone,
  `FindIndexAfterOption` returns -1 and the entry would fall to the end). Keep `SmithingTownCondition`
  (Craft access gate) and its disabled tooltip on the remaining entry.
- Remove only what the removed option used: `SmithingTownConsequence`, `ReportSummary`,
  `NothingToDoMessage`, `ActionsRefusedMessage` (`SmithingBehavior.cs:170-266`), strings
  `SmithingSuite_MenuOption`, `SmithingSuite_NothingToDo`, `SmithingSuite_ActionsRefused` (EN and DE),
  now-wrong comments and class docs. Keep `HeroSummaryMessage`, `RunFailedMessage`, `CreateRunOptions`
  and `SmithingRun.Execute(connector, options, trace)` unconditionally (unit tests and SM-1/SM-2 use it).
- `HealthScenario` (`HealthScenario.cs:22,169-174`) checks the own option id: switch it to
  `smithingsuite_overview` (once, directly after `town_smithy`) and assert `smithingsuite_town` is absent.
- Nothing opens by itself; no new menu entry (hold from `T-0622`).

## Acceptance criteria

Unit (engine-free, `tests/SmithingSuite.Tests`):
- [x] AC1 `PlanGapAnalyzer`: one test per rule, the suppression order, the fallback, the owner's case
      (full stamina, Hardwood 1, no weapons: smelt rule 2 + refine rule 3 with the formula's counts, no
      stamina line), a stamina-only case and share 0.
- [x] AC2 Exclusions: an excluded stack is never smelted in SMELT or REST SMELT, by any smith; charcoal
      refines are recomputed for the remaining smelts (simulated stock never negative); the fingerprint is
      unchanged by exclusions; two stacks of one item with different modifiers stay separate rows.
- [x] AC3 Every new or changed text is in the EN and DE XML; `LocalizationPlaceholderTests` green.

In-game (rig, screenshots viewed):
- [x] AC4 (superseded by Slice 10: the overview now opens from a button on the crafting screen; the town menu keeps
      only `smithingsuite_auto`, "Smelt and refine automatically") Town menu shows exactly one Smithing Suite entry, `smithingsuite_overview`, directly after
      "Enter smithy" - screenshot `town-menu` before (job `20261215-125935-8deb`) and after; check
      `menu.smithing-options` tightened to exactly that; `HealthScenario` green.
- [x] AC5 Owner's empty state (stamina full, Hardwood 1, no weapons): reasons block names the concrete
      gaps, no stamina line - screenshot `overview-empty-hardwood`. Fully empty roster - `overview-empty`.
- [x] AC6 Filled state shows the explain line, toggles and renamed buttons - `overview-filled`. Unticking
      the weapon stack re-plans without it and lists it under "Left out" - `overview-left-out`; "Smelt and
      refine now" then executes exactly the shown plan (executed == previewed, the left-out stack's count
      unchanged, live stock == `preview.After`).
- [x] AC7 SM suite green (all scenarios).

## Implementation steps

| # | Step | Verify |
|---|---|---|
| 0 | Scenario only: `town-menu` screenshot + `menu.smithing-options` check; rig run on unchanged mod = "before" (done: da0e361, job `20261215-125935-8deb`) | screenshot shows both entries |
| 1 | `PlanGapAnalyzer` + texts (EN/DE) | AC1, AC3 |
| 2 | Exclusions: `Preview` argument, `PlanSmelts` filter, `RunPreview`, `StackKey` on rows | AC2 |
| 3 | Overview VM + prefab: explain line, reasons block, toggles, Left out section, tooltips, renames | build, AC3 |
| 4 | Remove `smithingsuite_town` and its only-used code/strings; anchor on `town_smithy`; HealthScenario | build, grep |
| 5 | Scenarios: owner's empty state, left-out + execute, screenshots; tighten the menu check | AC4-AC7 |
| 6 | README, CHANGELOG, `tests/InGame/README.md` | review |

## Risks

- No checkbox is used in the mod yet [V-SRC: grep of `UI/Prefabs`]. Use a `ButtonWidget` with
  `IsSelected` + `DominantSelectedState` (as `AdvisorPopup.xml:149`) and a vanilla checkbox brush
  [OPEN O1: brush name from the vanilla prefabs before step 3].
- The rig runs in English; German widths are checked by text length review only [A].
- The in-window path has no retry after a refused action (only the one-click path had it); a refused
  action is reported and the window re-plans.

## Status

- 2026-12-15: spec written (owner session, ticket `T-0624`). Part B approved by the owner (`T-0622` V1).
- 2026-12-15: spec review folded in (menu anchor, HealthScenario, exclusions outside the options check,
  filter inside `PlanSmelts`, pooled charcoal, `StackKey` on rows, reason rules and placement). Recipe
  toggles moved out of this slice.
- 2026-12-15: built (steps 1-6) and proven on the rig. Before: job `20261215-125935-8deb` (town menu with
  three smithing entries). After: job `20261215-143244-71c9` and, after the code-review fixes, job
  `20261215-144001-92dc` (SM 9/9 each). Screenshots `town-menu` (only "Plan smithing..." after "Enter
  smithy"), `overview-empty-hardwood` (owner's state: "Nothing to smelt: no weapon that can be smelted is
  in your inventory." and "Nothing to refine: 1 Iron Ore + 1 Charcoal -> 2 Crude Iron needs 1 Iron Ore (you
  have 0) and 1 Charcoal (made from 2 Hardwood, you have 1)."; no stamina line), `overview-empty`,
  `overview-filled`, `overview-left-out` ("Left out (1)" directly after Smelting, the other stack still
  smelts). The window's confirmed run smelted exactly the previewed 3 of the other stack, left the
  left-out stack at 12 and ended with live stock == `preview.After`. Review fix: with Hardwood >= 2 and no
  ore the refine reason names the iron recipe (was the "No reason found" fallback). Unit tests 246; the last commit (tests, budget wording, a comment) changes no rig-tested path.
