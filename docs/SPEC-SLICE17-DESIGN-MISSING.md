# Slice 17 - What this design is missing, and "Refine missing" (T-0679)

## Problem
On the Smithing (forging) tab vanilla shows the design's material cost as red "-n" above the material bar, but not what
is missing or how to get it. In the player's game the design needed 4 Wrought Iron + 1 Charcoal with 2 Wrought / 5
Charcoal (reserve) / 1 Hardwood in stock: crafting was blocked and nothing told him which refine steps would unblock it.
Slice 15 keeps a charcoal reserve for automatic runs; the player may want to spend it for this design.

## Decisions (adopted per standing approval, coordinator 2026-12-16)
- D1 Forging tab only. When the current design needs more of any crafting material than the party holds, one line
  appears just above the vanilla material bar: "Missing for this design: 2 Wrought Iron, 1 Charcoal" (EN/DE, material
  names from the game). Hidden when nothing is missing. Updates whenever the design or the stock changes.
- D2 Next to it a button **Refine missing** (EN/DE). It plans refine steps that cover exactly the missing materials
  (recursively: Crude -> Wrought needs Crude + Charcoal; Charcoal from Hardwood), using the party's smiths and their
  stamina like the auto run (best yield, lower cost, roster order). It refines only what the design needs, nothing more.
- D3 The button may use the charcoal reserve. When the plan would take charcoal below the reserve, the button's tooltip
  says so ("Uses 2 of your 5 reserve charcoal"), and the first such click per session asks once (inquiry with the
  numbers). Without reserve use, no question.
- D4 If the missing materials cannot be covered (no ore, no hardwood, no stamina), the button is disabled and the line
  says why in one short clause ("needs 2 more Hardwood", "no smith has stamina left"), reusing the gap wording style of
  the smithy overview where it fits.
- D5 Engine-free planner in `src/Logic` (unit-tested) built on the existing refine planner pieces (formulas, routing,
  stock, floors) - no second refine engine. Execution goes through the same connector path as the auto run.
- D6 Proof log: `RUN source=design-missing ...`, `REFINE ... why=design need=<Material>:<n>`, `RUN-END ...`
  (same format rules as SPEC-SLICE11); one `UI button=smithingsuite_refine_missing` line per click.
- D7 Workshop-level UI consistent with the mod's other crafting-screen elements; the line and button lie inside their
  panel (geometry check) and never overlap the vanilla material bar or the smith card. No save data.

## Acceptance criteria
- AC1 Unit tests: missing-material computation from design cost and stock; plan covers exactly the need (incl. charcoal
  from hardwood and the Crude -> Wrought chain); never more than needed; reserve use is reported; impossible needs give
  the right reason; finite stamina bound.
- AC2 Rig scenario `smithing.design-missing` (own suite SMNEED): stock Crude 143, Wrought 2, Iron 0, Steel 2, Fine 38,
  Hardwood 1, Charcoal 5; a design needing 4 Wrought + 1 Charcoal (or the closest vanilla design the scenario can set
  up); checks the line text (EN), clicks the button via the existing click helper, confirms the reserve inquiry, then
  Wrought >= need and Charcoal >= need, so vanilla's main action (craft) is enabled; ONE screenshot of the forging tab
  with the line and button before the click; geometry check.
- AC3 Proof lines per D6; EN/DE strings; CHANGELOG and README updated; existing SM suite green.
