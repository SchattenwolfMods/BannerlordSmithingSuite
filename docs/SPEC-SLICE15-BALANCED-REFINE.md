# Slice 15 - Balanced refining and a charcoal reserve (T-0677)

## Problem
The auto run refines the highest reachable iron tier first (`RefinePlanner.TryPlanNextStep`, `IronTiersDescending`),
uses no floors (`SmithingRun` passes `floors = null`) and makes charcoal only just in time. In a real game this turned
the last Wrought Iron, Iron and all 12 Charcoal into one more Steel and Fine Steel bar (proof log
`RUN-END ... Iron2:1->0, Iron3:3->0, Iron5:37->38, Charcoal:12->0`). The player then could not craft a design that
needs 4 Wrought Iron and 1 Charcoal, and 138 Ore / 145 Crude Iron were stuck because every refine step needs charcoal.
Player feedback: raising the tiers evenly helps crafting.

## Decisions (adopted per standing approval, coordinator 2026-12-16)
- D1 New MCM setting **Refine goal**: `Balanced` (new default) or `Highest tier` (the behaviour before this slice).
- D2 New MCM setting **Target bars per tier** (int 0..100, default 10). Applies to the six iron tiers Iron1..Iron6.
- D3 New MCM setting **Charcoal reserve** (int 0..50, default 5). Applies in BOTH goals and to every automatic action
  (refine and smelt phases, rest smelt). Auto runs never take charcoal below the reserve, not even to serve a design.
  0 restores the old just-in-time behaviour. (Supersedes SPEC D4 "no charcoal stockpiling".)
- D4 Charcoal is made from hardwood up to the reserve plus what the planned steps need; the reserve is filled before
  iron steps when wood allows. With no wood and charcoal at the reserve, nothing that needs charcoal is planned.
- D5 Balanced order: fill the LOWEST iron tier whose stock is below the target first. A step must not take its input
  tier below that tier's target; when it would, the planner first raises the input tier (recursively down to Ore),
  then fills the higher tier from that surplus. Ore has no target (raw material, floor 0). Byproducts (e.g. Iron1
  from some recipes) simply count toward their tier.
- D6 Surplus: once every iron tier is at or above its target, the planner advances tiers as before (highest tier
  first) but with floors = target for every iron tier and the charcoal reserve, so Fine Steel / Thamaskene still grow
  from surplus and no tier is drawn below its target.
- D7 Stamina limits, smith routing (best yield, lower cost, roster order) and the smelt share stay unchanged.
- D8 No save data. Settings live in MCM only; existing saves load unchanged.

## Deviations adopted during implementation (adopted per standing approval, coordinator 2026-12-16)
- The goal setting is a bool MCM switch "Balanced Refining" (on = Balanced, off = Highest tier) instead of a
  two-value dropdown: MCM v5 `Dropdown` has no precedent in this repo and its localisation is unverified.
- The surplus phase (D6) runs whenever no tier can be raised, not only once every tier is at target: a tier that
  is below target but cannot be raised (no ore, no wood, or its input tier sits exactly at target with nothing to
  raise it from) must not block all further work. The target floors still hold for every tier.
- The "why is nothing planned" explanations (`PlanGapAnalyzer`) count the charcoal reserve: it is added to a
  smelt's charcoal need and taken out of the charcoal available to refining, and the text says that charcoal is
  kept as a reserve (EN/DE).

## Acceptance criteria
- AC1 Unit tests (engine-free, `tests/SmithingSuite.Tests`): with the player's stock (Ore 138, Iron1 145, Iron2 0,
  Iron3 0, Iron4 2, Iron5 38, Iron6 0, Wood 15, Charcoal 0) and enough stamina, the Balanced plan raises Iron2 and Iron3
  above 0 before any Iron4/Iron5/Iron6 output, and ends with Charcoal >= reserve (wood permitting).
- AC2 Unit tests: no planned step takes Charcoal below the reserve (both goals, refine and smelt planners); with
  Charcoal == reserve and Wood < 2 nothing needing charcoal is planned; reserve 0 reproduces the old plans
  (existing tests stay green under `Highest tier` + reserve 0).
- AC3 Unit tests: with every tier above target, surplus is refined upward and no tier ends below its target.
- AC4 Proof log: each `REFINE` line carries `why=fill tier=<Tier> have=<n> target=<t>` or `why=surplus`
  (or `why=charcoal reserve=<r>` for wood->charcoal); `RUN` line carries `goal=<balanced|highest> target=<t>
  reserve=<r>`. `ProofLogFormatTests` extended.
- AC5 MCM: three settings with EN and DE texts, defaults as above, bridged through `SmithingSuiteConfig`.
- AC6 Rig scenario `smithing.balanced-refine` (own suite, see below): sets the player's stock, runs one auto run,
  checks AC1/AC2 in game, proof lines present, one screenshot of the smithy overview after the run.
- AC7 Existing SM suite stays green; CHANGELOG entry; README settings table updated.
