# Slice 19 - Adjustable refine targets (design note, T-0699)

Status: BUILT. Decisions: A one "Tier curve" slider; B no stop-at-target switch; C Hardwood reserve applies to auto refine/smelt and manual bulk steps (Shift/Ctrl, hold Enter), not to "Refine missing", and wins over the charcoal reserve.

## Feedback (21.12., in substance)
Bars should be stockable to a goal the player sets, not always refilled to the maximum. Balanced (bars grow evenly,
what is smithed is refilled first) should be the default. Wanted: a goal / "curve" for all tiers and a per-material
reserve ("I still need X Hardwood left"). Only producible materials make sense (Ore and bought iron are inputs).
"Full" is not important.

## What is configurable today (MCM "Production", all engine-free via `RefinePolicy`)
| Setting | Default | Effect |
|---|---|---|
| Balanced Refining (bool) | **ON** (code default in `SmithingSuiteConfig` and MCM class since Slice 15) | ON: lowest tier below target first, then surplus upward. OFF: highest tier first, no targets (= "refill to max") |
| Target Bars per Tier | 10 (0..100) | one value for Iron1..Iron6; no step takes a tier below it |
| Charcoal Reserve | 5 (0..50) | no automatic action (refine, smelt, rest smelt) and no Shift/Ctrl bulk step takes charcoal below it; Hardwood is refined up to it first |
Not configurable: per tier target, Hardwood floor, stopping at target (the surplus phase always refines upward with
every tier held at its target). Manual single click is vanilla; "Refine missing" may dip into the charcoal reserve.

**Default finding:** Balanced is already the default in the code. If the player had to switch it on, his MCM file or his
deployed build predates Slice 15 (no MCM config file was found to check). No code change needed for D1; proposal: keep
the bool and verify on the next deploy that a fresh profile shows "on".

## Proposed new settings (MCM, `Production` group, EN/DE)
- **N1 Tier Curve (% of lower tier)**, 10..100, default 100. Target of tier t = round(base x (p/100)^(t-1)), base = the
  existing "Target Bars per Tier". 100 = flat (today). Example base 10, 70 %: 10 / 7 / 5 / 3 / 2 / 2.
  One slider gives "what the curve looks like" for all six tiers without six sliders. Applies in Balanced only.
- **N2 Hardwood Reserve**, 0..200, default 0 (= today). Same rule as the charcoal reserve for material Wood: no
  automatic action (charcoal making for refine, smelt, rest smelt) takes Hardwood below it; bulk steps keep it too.
  Hardwood is also crafting stock, which is why a floor matters.
- Charcoal reserve stays (N3 = existing). Iron tiers need no reserve: in Balanced the target IS the floor.

## Interaction with Balanced
Floors = per-tier target (curve) + Charcoal reserve + Hardwood reserve (`RefinePolicy.ReserveFloors/SurplusFloors`).
Both reserves hold in BOTH goals. The Hardwood reserve wins over the Charcoal reserve: charcoal is only made from
Hardwood above the Hardwood reserve; the plan-gap text and the overview say so. Surplus phase unchanged.
`IsSameAs`/run fingerprint include curve and Hardwood reserve (stale previews are discarded when they change).

## Where the UI lives
MCM only: two integer sliders for global values fit the rule "global switches stay in MCM". A Gauntlet panel (per tier
steppers in the smithy overview) is the follow-up if the player wants per tier values (open choice C).

## Proof log and tests
`RUN` line gains `curve=<p> woodres=<n> targets=<t1>/../<t6>`; `REFINE why=fill ... target=<t>` carries the per tier
target. Unit tests (fail-before/pass-after): curve arithmetic and rounding, curve 100 == old plans, Hardwood floor
holds in both goals and blocks charcoal making, reserve interaction, fingerprint. Rig: SM suite plus the balanced
refine scenario; a 32:9 check is only needed if a panel is built (not in this proposal).

## Open choices
- **A. Curve shape**: one "% of lower tier" slider (recommended) / six per tier sliders in MCM (clutter) / Gauntlet panel.
- **B. Stop at target**: add a switch "Refine surplus upward" (OFF = stop once every tier is at target, saves ore and
  wood). Recommended: NOT now; the player likes growth, and target 0 / low targets already limit it.
- **C. Hardwood reserve scope**: auto + bulk (recommended, consistent with charcoal) vs. also "Refine missing"
  (recommended: no, an explicit design order may use it; "Refine missing" has no reserve tooltip; the overview note and the bulk/hold stop messages name it).

## Stamina finding (b), measured
- The mod never changes costs: `SmithingModel.GetEnergyCostForSmelting/Refining` are only read
  (`SmithingConnector`), all spending is vanilla `DoRefinement/DoSmelting`. Shift x5, Ctrl bulk, hold Enter and
  "Refine missing" only repeat the vanilla action faster (they stop at the vanilla stamina floor of 10).
- The ONLY stamina write in the mod is `TravelStaminaBehavior` (`SetHeroCraftingStamina`, line 152): hourly recovery
  while travelling OUTSIDE settlements, default ON, rate 1.0 = vanilla settlement rate (5 + Crafting x 0.025 per
  hour, +Athletics perk), deliberate since Slice 6 (user request 2026-07-26). Vanilla only recovers inside settlements.
- Proof log (rig data, 159 days with runs): travel recovery 39,859 vs. 56,776 stamina spent = 70 % of smithing
  stamina came from travel. This is probably what feels like "too much stamina". Not a bug. Lever already there:
  MCM "Recover Stamina While Travelling" (off) or "Travel Recovery Rate" (0..2). Nothing changed.
