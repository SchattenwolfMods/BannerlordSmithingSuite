# Bannerlord Smithing Suite

A gameplay mod for Mount & Blade II: Bannerlord (v1.5.7, War Sails)
that takes the tedium out of smithing **without taking the game out of it**.

## What it does

**Production automation.** One menu option in any town smelts and refines across every smith in your
party — cycling through them the way you would by hand, routing work by their perks, and stopping
when their crafting stamina runs out. Each smelt costs one charcoal, as in the vanilla smithy: the
run first refines hardwood into charcoal (by the smith with the best charcoal yield) and never smelts
more than the charcoal allows. Stamina left after refining goes into a second smelting pass.

It never smelts a stack you locked in the inventory, a weapon you smithed yourself, or anything of
Fine quality or better. An optional value limit protects more expensive weapons as well.

**A smithy overview.** A second town option, *Plan smithing...*, opens a window that shows the whole
run before anything happens: every smith's stamina now and after, each planned smelt and refine with
the reason it was chosen, the nine materials before and after, and the stacks that are protected and
why. *Execute* asks once (smelting cannot be undone) and then runs exactly that plan; if the
inventory changed in the meantime, nothing runs and the window shows the new plan.

**A crafting advisor.** Weapon crafting stays a deliberate manual act, but the vanilla crafting
screen gets an inline panel that scores the current design on named, explained axes and can suggest
a better combination of pieces and part scales for the weapon form you already chose.

## The design principle

Existing smithing automation mods remove the crafting-stamina limit and make smithing overpowered.
This one does not. It calls the game's own `DoSmelting` and `DoRefinement` operations in a loop and
stops when stamina is spent — **it clicks faster, never cheaper**. It pays every cost the vanilla
smithy charges: stamina, and the one charcoal per smelt that the vanilla screen requires before it
enables the smelt button. (`DoSmelting` itself does not check charcoal, so the mod checks it before
every smelt; versions before Slice 7 missed this and smelted without charcoal.)

The one deliberate exception is opt-out and clearly marked: crafting stamina can optionally recover
while travelling, not only while parked in a settlement. It is off with a single switch.

The advisor's effective-damage numbers are the engine's own — the armour formula is taken verbatim
from `DefaultStrikeMagnitudeModel`, not from community guesswork. Only the *weighting between* axes
(speed vs reach vs damage) is opinion, and it is exposed as tunable settings that say so.

## Requirements

- Mount & Blade II: Bannerlord v1.5.7 (War Sails)
- [Mod Configuration Menu v5](https://steamcommunity.com/sharedfiles/filedetails/?id=2859238197) (required)
- [UIExtenderEx](https://steamcommunity.com/sharedfiles/filedetails/?id=2859222409) (optional — only
  the inline crafting advisor needs it; everything else works without it)

## Installation

There is no Workshop or Nexus release yet — build from source until the first release. See
[CONTRIBUTING.md](CONTRIBUTING.md) for setup and build instructions.

## Settings

Configured via MCM, in four groups: **General** turns verbose file logging on or off. **Production**
controls how a smith's crafting stamina is split between smelting and refining, and an optional
value limit above which weapons are never smelted (0 = off). **Travel** toggles
optional stamina recovery while the party travels, and its rate relative to resting. **Advisor**
exposes the axis weights (speed vs reach vs damage vs value) and the search budget the optimizer
uses — these weights are a labelled opinion, not engine truth.

## Save safety

Nothing is persisted in the save. The one lasting side effect of removal: heroes keep whatever
crafting stamina they recovered while travelling; vanilla simply stops topping it up outside
settlements.

## Status

**In testing. Not released.** Production automation, the smithy overview window and the crafting
advisor (including Apply) have been verified in-game on the test rig. Expect rough edges.

## Design documents

The `docs/SPEC*.md` files record how the mod was designed, slice by slice — including the
decompiled engine anchors each decision rests on, and the corrections made when in-game testing
disproved an assumption.

## License

MIT — see [LICENSE](LICENSE).
