# Smithing Suite - Slice 7: Charcoal rule, perk routing, rest pass and smelt guards

Follow-up spec to `SPEC-SLICE6.md`. Package "S-A" from the v1.5.7 review (2026-12-14).
Target: Bannerlord v1.5.7 with War Sails.

## Problem

1. **Smelting is free of charcoal - a vanilla rule is skipped.** Vanilla charges one charcoal per
   smelt. `DefaultSmithingModel.GetSmeltingOutputForItem` ends with `AddSmeltingReductions`, whose
   last line is `quantities[8]--` (ordinal 8 = Charcoal), so the smelt output carries `-1` charcoal.
   `CraftingVM.HaveMaterialsNeeded` greys out the smelt button when any resource would go below 0.
   But `CraftingCampaignBehavior.DoSmelting` itself does not check - it just calls
   `ItemRoster.AddToCounts(charcoal, -1)`. The mod calls `DoSmelting` directly and only checks
   stamina (`SmithingConnector.ExecuteSmelt`). Evidence: `smithingsuite.log`, run
   2026-07-26 13:53:05 local: charcoal 2 before the run, 130 weapons smelted, charcoal 0 after.
   This breaks the mod's founding rule "faster, never cheaper".
2. **Refining ignores yield perks.** `GetRefiningFormulas(hero)` is per hero: `CharcoalMaker` turns
   Wood 2 into Charcoal 3 instead of 1, `IronMaker` turns IronOre 1 + Charcoal 1 into Iron1 3
   instead of 2, `SteelMaker 1-3` unlock the higher tiers. `RefinePlanner` walks smith by smith and
   only sorts by `PracticalRefiner`, so whoever comes first in the roster makes the charcoal, even if
   another smith would make three times as much from the same wood.
3. **Stamina left after refining is wasted.** `SmithingRun` has two phases. When the refine phase
   runs out of work (no iron inputs, no wood), the remaining stamina regenerates against the cap and
   is lost, while smelt candidates are still waiting.
4. **Nothing protects valuable or personal weapons from smelting.** `GetSmeltCandidates` only honours
   the inventory lock. A weapon the player smithed, a `Fine` or `Masterwork` item, or a freshly
   bought companion weapon in the party inventory is smelted like loot. Candidates are also keyed by
   item id only, so `ExecuteSmelt` takes the first matching stack - possibly the `Fine` one.

## Context (verified by decompile, ilspycmd, v1.5.7)

```csharp
// DefaultSmithingModel
public override IEnumerable<Crafting.RefiningFormula> GetRefiningFormulas(Hero weaponsmith)
{
    // [0] Wood 2 -> Charcoal (CharcoalMaker ? 3 : 1)
    // [1] IronOre 1 + Charcoal 1 -> Iron1 (IronMaker ? 3 : 2)
    // [2] Iron1 1 + Charcoal 1 -> Iron2 1
    // [3] Iron2 2 + Charcoal 1 -> Iron3 1 + Iron1 1
    // SteelMaker:  Iron3 2 + Charcoal 1 -> Iron4 1 + Iron1 1
    // SteelMaker2: Iron4 2 + Charcoal 1 -> Iron5 1 + Iron1 1
    // SteelMaker3: Iron5 2 + Charcoal 1 -> Iron6 1 + Iron1 1
}
public override int[] GetSmeltingOutputForItem(ItemObject item)   // sums piece materials, then
private void AddSmeltingReductions(int[] q) { /* top iron tier -1, next +1 */ q[8]--; }

// CraftingCampaignBehavior.DoSmelting: adds every non-zero output via AddToCounts, removes the
// item, spends stamina - no material check.

// CraftingVM
private bool HaveMaterialsNeeded()
    => !PlayerCurrentMaterials.Any(m => m.ResourceChangeAmount + m.ResourceAmount < 0);

// TaleWorlds.Core
public enum ItemQuality { Poor, Inferior, Common, Fine, Masterwork, Legendary }
ItemModifier.ItemQuality   // no modifier = Common
ItemObject.IsCraftedByPlayer   // set only by CraftingCampaignBehavior for player-made items
```

`ItemObject.IsCraftedWeapon` is true for most vanilla weapons (they are built from pieces), so it
is not a "player made" signal - AutoTraderSpeed's `SellGate` uses `IsCraftedByPlayer` for the same
reason.

## Approach

### A. Charcoal rule (problem 1)

- `SmeltCandidate` carries `CharcoalDelta` = `GetSmeltingOutputForItem(item)[8]` (normally `-1`;
  computed per item instead of assuming `-1`, so a modded piece that yields charcoal stays correct).
- `SmeltPlanner.Plan` takes the material stock. It simulates charcoal and wood. A smelt is planned
  only if `charcoal + CharcoalDelta >= 0` after the action.
- If charcoal is short and wood is there, the planner first plans a **wood -> charcoal refine**
  inside the smelt phase, paid from the same smelt stamina share. The producer is the smith with the
  highest charcoal yield (CharcoalMaker), then the lower refine cost, then roster order. A charcoal
  refine is planned only if afterwards at least one smith can still pay for the smelt it is for.
- `SmeltPlan` gets `CharcoalActions` (refine actions). They execute before the smelt actions.
- Hard guard at the engine boundary: `ExecuteSmelt` re-reads live charcoal and refuses
  (`false`, logged reason "not enough charcoal") if the smelt would push it below 0. Same
  defensive pattern as the existing live stamina re-check.

### B. Perk routing in the refine phase (problem 2)

`RefinePlanner` becomes action-major instead of smith-major. Each step:

1. Pick the best iron action across all smiths with stamina left, judged on its non-charcoal
   inputs: highest tier first; ties: higher primary output count (IronMaker), then lower refine
   cost (PracticalRefiner), then roster order, then formula index.
2. If charcoal covers it, plan it. If not, plan a charcoal refine just in time by the best producer
   (yield, then cost, then roster), but only if afterwards some smith can still pay that iron
   action; then pick again.
3. Stop when there is no iron action or no way to get its charcoal.

Charcoal is made just in time, like in the smelt planner, not up front. An earlier draft made
charcoal "while it is below the total remaining capacity"; with few iron inputs that stockpiles
charcoal nobody uses and takes the stamina the rest pass (C) needs.

Every `RefineAction` records a `RefineRoutingReason` at the moment of assignment
(`HigherYield`, `LowerCost`, `RosterOrder`, `OnlyCandidate`), like `SmeltRoutingReason`. The Slice 7 UI spec
(Phase 2) shows it.

The refine phase no longer turns wood into charcoal that nothing in the phase will consume. That
stamina goes to the rest pass (C) instead.

### C. Rest pass (problem 3)

`SmithingRun` gets a third phase, **REST SMELT**, after REFINE: a fresh snapshot, 100 % of the
remaining stamina, the same `SmeltPlanner` (with charcoal production and guards). Skipped when no
smith can pay for one smelt, and when the smelt share is 0 (D7). Its counts add to the smelt counts in the run report.

### D. Smelt guards (problem 4)

- Candidates are per roster **stack** (item + modifier). `SmeltCandidate.StackKey` = the inventory
  lock key (item id + modifier id); `SmeltAction` and `ExecuteSmelt` use it, so the exact stack is
  smelted.
- New engine-free `SmeltGuard.Evaluate(candidate, rules)` returns a `SmeltBlockReason`:
  `None`, `Locked`, `PlayerCrafted`, `QualityFineOrBetter`, `AboveValueLimit`.
- Fixed rules: locked, player-crafted, quality `Fine` or better are never smelted.
- MCM setting `Production: Max Smelt Value` (integer, `0` = off, default `0`): stacks with an item
  value at or above the limit are not smelted. Compared against the same base `ItemObject.Value`
  the research priority already uses.
- Blocked stacks stay in the candidate list with their reason, so the trace (and later the UI)
  can show the block list.

## Decisions

- **D1 Charcoal for smelting comes from the smelt share.** Recommended. Alternative: smelt only with
  charcoal already in stock - rejected, the maintainer's decision is "first refine wood to charcoal, then
  smelt at most as often as charcoal allows".
- **D1a The charcoal rule is mandatory, no switch** (owner, 2026-12-14). Charcoal is scarce on the
  market (it is a trade good, but no workshop in `spworkshops.xml` produces it), while hardwood is a
  common trade good. So the run makes its charcoal from hardwood. Rejected: an MCM switch to smelt
  without charcoal. Expected cost (calculated, not measured): about 38 % fewer smelts per run for a
  smith without perks, about 17 % with CharcoalMaker, PracticalRefiner and PracticalSmelter.
- **D2 Charcoal cost read from the game per item**, not hard-coded `1`.
- **D3 Fixed guards, one optional limit.** Player-crafted and `Fine+` have no switch (the request
  says "never"); only the value limit is configurable and off by default. Alternative: switches
  defaulting on - more settings for no known use.
- **D4 No charcoal stockpiling without a consumer** in the refine phase; the rest pass gets that
  stamina. If there are neither iron inputs nor smelt candidates, the stamina stays unused.
- **D5 Greedy routing, not an optimiser.** The best charcoal producer may also be the only
  `SteelMaker3` smith; greedy accepts that charcoal comes first while it is short.
- **D7 Smelt share 0 turns smelting off entirely** (found in code review, decided 2026-12-14). The
  rest pass (C) runs only when the share is above 0; otherwise a player who set 0 to refine only
  would still see weapons smelted. The MCM hint says so.
- **D8 Refine reason `OnlyCandidate`** when no other smith could do an equivalent action, so the log
  and the Slice 8 UI do not call a forced choice "roster order".
- **D6 Companion gear protection = these guards.** CompanionManagementSuite needs no interface as
  long as bought gear is either equipped right away, locked, `Fine+`, or above the value limit.
  Hand-over note in the shared session notes.

## Scope

**In:** A-D, unit tests, trace lines, MCM setting + English strings, in-game scenarios
SM-4 (charcoal) and SM-5 (guards), README / CHANGELOG.

**Out:** German translation, advisor changes, the Gauntlet overview (Phase 2 spec
`SPEC-SLICE8-UI.md`), crafting orders, any `SmithingModel` override.

## Acceptance criteria

Unit (engine-free):
- [x] AC1 With charcoal 0 and wood 0, the smelt plan is empty.
- [x] AC2 With charcoal `c` and no wood, at most `c` smelts are planned (delta `-1`).
- [x] AC3 With charcoal 0 and wood, charcoal refines are planned first, by the highest-yield smith,
      and smelts never exceed the simulated charcoal.
- [x] AC4 Charcoal refines and smelts together never exceed a smith's budgeted stamina.
- [x] AC5 Refine: a CharcoalMaker smith makes the charcoal; an IronMaker smith refines ore;
      a PracticalRefiner wins a yield tie; reasons are recorded.
- [x] AC6 Refine makes no charcoal when no iron formula has its other inputs.
- [x] AC7 The rest pass smelts with leftover stamina, limited by charcoal; it is skipped when no
      smith can pay one smelt.
- [x] AC8 Locked, player-crafted, `Fine+` and above-limit stacks are never planned; a limit of 0
      blocks nothing; `Common`, `Poor`, `Inferior` stacks are smelted.
- [x] AC9 Existing tests stay green (adapted where the signature changed).

In-game (test rig):
- [x] AC10 SM-4: no wood, no charcoal -> nothing smelted, weapons unchanged; wood but no charcoal
      -> charcoal is refined first and smelted count <= charcoal made; charcoal never drops below 0.
- [x] AC11 SM-5: a locked, a player-crafted, a `Fine` and an above-limit stack survive a run in which
      an ordinary stack is smelted.
- [x] AC12 SM-1 to SM-3 and Health green on v1.5.7.

## Status

- Approved: The maintainer, 2026-12-14 ("alles Empfohlene umsetzen", relayed by the analysis session).
- D7 and D8 (from code review): adopted per standing approval, 2026-12-14.
- Known limitation (accepted): the planners simulate charcoal and wood only; the connector's live
  guard checks all nine material slots like vanilla. A modded item whose smelt output removes another
  material could be planned, then refused at execution (logged, not counted). Vanilla items are not
  affected.
- In-game AC10-AC12: green in rig job `20261215-073204-c304` (2026-12-15, SmithingSuite `f2f5a75`): health, SM-1 (smelt-then-refine), SM-2 (nothing-to-do), SM-3 (travel-stamina), SM-4 (charcoal-limit), SM-5 (smelt-guards) all Passed. SM-1 measured: SMELT phase spent 48 of a 50 share, REFINE phase 8 of 8 planned refines executed.
- Fixes `SPEC-SLICE6.md` AC7: its verified run smelted without charcoal (see note there).
