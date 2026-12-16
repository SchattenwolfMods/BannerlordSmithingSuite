# Slice 16 - Shift / Ctrl on the smelt and refine button (T-0678)

## Problem
In vanilla 1.5.7 every click on the smithing screen's main action button smelts one item or runs one refine recipe
(`CraftingVM.ExecuteMainAction` -> `SmeltingVM.TrySmeltingSelectedItems` / `RefinementVM.ExecuteSelectedRefinement`;
decompiled: no Shift/Ctrl handling, no count). Player feedback: Shift = x5, Ctrl = all possible.

## Decisions (adopted per standing approval, coordinator 2026-12-16)
- D1 Smelt and Refine tabs only. Shift+click = repeat the current action up to 5 times; Ctrl+click = repeat as long as
  it is possible (stamina, materials, items left). Crafting (the Smithing tab) is NOT multiplied.
- D2 Each repetition goes through the same vanilla path as a single click (`ICraftingCampaignBehavior.DoSmelting` /
  `DoRefinement`), checks stamina and inputs before every step and stops at the first impossible step. Bulk steps
  keep the charcoal reserve of Slice 15 (stop `reserve`) so Ctrl cannot recreate the "all charcoal gone" state; a plain
  single click stays exactly vanilla and may use the last charcoal. The reserve is the MCM setting "Charcoal reserve"
  (`SmithingSuiteConfig.CharcoalReserve`, Slice 15), read through the seam `BulkCharcoalReserve.Current()`; it applies to
  bulk smelts (charcoal left after the step) and to bulk refines of recipes that consume charcoal (net charcoal change
  negative); recipes that make charcoal are never held back.
- D3 Bulk smelt (Shift or Ctrl) repeats the SAME selected item kind and never smelts an item that is locked (vanilla
  lock = the player's "keep" mark) or equipped by any hero. Ctrl-smelt asks once per game session with an inquiry
  that names the count and the item names ("Smelt 7 items: 3x Falchion, 4x ...? Locked and equipped items are
  skipped."); Shift-smelt (max 5) asks the same once per session. Refining asks nothing (nothing is destroyed).
- D4 Visible hint (EN/DE): the main action button gets a tooltip on the Smelt and Refine tabs: "Shift: up to 5x -
  Ctrl: as many as possible". Workshop-level UI: follow the existing Gauntlet patterns of this mod.
- D5 Implementation preference: a UIExtenderEx ViewModel mixin on `CraftingVM` plus a prefab patch on
  `MainActionButtonWidget` (Crafting.xml, SandBox) over a Harmony patch; Harmony only if the mixin route cannot work
  (then say why). Modifier keys are read through a small engine-free abstraction so tests and rig scenarios can set
  them without a real keyboard.
- D6 Proof log: one line per bulk action, e.g. `BULK action=refine recipe="..." mode=ctrl asked=n done=k
  stop=<stamina|materials|items|cap> stamina=a->b`.
- D7 No save data; the once-per-session flag lives in memory only.

## Acceptance criteria
- AC1 Unit tests (engine-free) for the repeat count logic: Shift caps at 5, Ctrl runs until the first impossible step,
  bulk smelt skips locked/equipped items and stops when none of the kind is left.
- AC2 Rig scenario(s) (own suite): with modifier state set through the abstraction, a real click on
  `MainActionButtonWidget` refines 5x (Shift) and until empty (Ctrl); bulk smelt shows the confirmation once (name +
  count in the text), skips a locked item, and smelts the rest after confirming. Screenshot of the tooltip or the
  confirmation.
- AC3 A plain click without modifiers behaves exactly like vanilla (one action).
- AC4 Proof line per bulk action (D6); EN/DE strings; CHANGELOG and README updated; existing SM suite green.
