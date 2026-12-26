# Changelog

All notable changes to this mod are documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

- Only two settings are left in the mod options: **Max Smelt Value** and **Recover Stamina While Travelling**. All other
  values are keys of `Configs\SchattenwolfMods\SmithingSuite.json` (same names, comments in the game's language, applied
  after a restart); the smelting share and the waiting switches are set by the overview slider and the town wait menu.
  Values you had saved are taken over once. A file that cannot be read is never overwritten and stops automatic smelting and refining.
  **Log to Screen** is gone.
- A settings problem pauses automatic smelting **and** refining: an unreadable file, settings that cannot be loaded, or an
  invalid value that holds back materials or stamina. The chat names every invalid value, and the Smithy overview says why
  nothing is planned. A slider value that cannot be saved is logged at once. Clicks in the vanilla smithy are unaffected.
- The wait menu tooltips name the town menu option instead of an "Auto key".
- Holding Enter now repeats forging only. Smelting and refining no longer repeat on a held Enter; Shift and Ctrl still do.
- Smithy overview: fewer elements. The list of blocked stacks is now one line (**Protected weapons**), the reason per
  action and the *Refresh* and corner close buttons are gone, and only the first reason why the plan is limited is shown.
  *Smelt and refine now* asks before it runs only when the plan smelts something.
- One chat line per run instead of one per smith. The town option runs without asking.
- Advisor buttons: the tooltip is one sentence on what a click does (no score and damage numbers), and the line under the
  buttons shows the search progress and the mode (on foot or mounted).
- Crafting advisor: **Suggest Best** now searches thoroughly instead of changing one part at a time. It combines parts
  and sizes, highest tier first, over several frames with the progress under the buttons; a second click or leaving the forging tab cancels. Small
  part collections are searched completely, very large ones only in their most promising combinations. Results are
  remembered in a file next to the proof log until your parts, skill or weights change. The setting
  `AdvisorFrameBudgetMs` replaces **Evaluation Budget** and **Search Time Budget**. If the game cannot rate any design, the advisor
  now says the search failed.
- Crafting advisor without a window: two buttons under Undo and Redo on the forging tab. **Suggest Best** now finds and sets
  the design in one click (Undo brings yours back) and turns grey once nothing better is found. The second button switches
  between fighting on foot and mounted. The advisor panel with its Apply and Close buttons is gone.
- Crafting advisor, mounted: reach counts half as much as before (`MountedReachWeight` 0.6 instead of 1.2), so it no longer
  trades damage and handling for length. A saved 1.2 was the old default and follows the new one; other values stay.
- Crafting advisor: among designs that rate at most half a point behind the best, it now takes the most valuable one.
  Such a design can be harder to forge. Saved search results are searched again once.
- Crafting advisor: the line under the two buttons names the mode it rates for, **Fighting on foot** or **Fighting mounted**.
- Crafting advisor: **Suggest Best** works for weapons whose only guard or pommel is "no guard" or "no pommel" (the pike);
  it said that an unlocked part is missing. Weapons that take these besides other parts try them too.
- Crafting advisor: **Suggest Best** now takes the best design from all your unlocked parts, whatever the smith's skill. A
  design above that skill is forged with worse quality odds. For a crafting order, designs up to the smith's skill still
  come first; only when none of them fills the order is a harder one set, and the chat names the skill it needs.
- Crafting advisor: new checkbox **Craftable only** under the two buttons, off by default and remembered. Ticked, it only
  takes designs up to the smith's crafting skill (the game's limit for smithing without penalty), and says so when none fits.
- Simpler smelt rule: the mod keeps a weapon from smelting only if it is worth more than **Max Smelt Value** (base value;
  weapons you smithed count like looted ones), if you locked it or left it out in the Smithy overview, or if merchants
  never sell it. Everything else may be smelted, whatever its quality, including your own work (1.0.0 always kept that and
  Fine or better); there is no option for this any more. **Max Smelt Value** now defaults to **10000** and protects
  weapons worth more than the value (before: that much or more). A value above 0 you saved earlier stays. A stored 0,
  the old default, is set to 10000 once, with a chat line; a 0 you set afterwards stays. Smelting cannot be undone.
- Crafting advisor: **Suggest Best** no longer prefers fast, weak weapons. Damage, speed, reach and handling are now each
  rated against strong weapons of the same class before your weights apply, so the combat score has a new scale (about
  100 = as strong as the best of the class).
- Crafting advisor: throwing axes are rated with their damage, which counted as 0 for most of their heads.
- Smithing while waiting can be switched in the game: the town's "Wait here for some time" menu shows **Smithing while
  waiting: on/off** and, while on, **Also smelt weapons: on/off** (both still off by default).
  Switching smithing on from that menu always starts with smelting off.
- Smithy overview: framed section panels and row plates, hero portraits on the smith cards, one
  size for all overview buttons with the footer centred, and the close button inside the window frame.
- Smithy overview window: restructured layout. The explanation is now a tooltip on the title, and the status message
  is one line under the plan.
- Fewer messages: a run the game refused or interrupted shows one line (details are in smithingsuite.log), the summary
  after waiting no longer lists bars per iron tier, and the advisor reports every empty result as **No better design**
  with its reason. Cancelling a search and setting all weights to 0 no longer post a message.

## [1.0.0] - first public release

- Release builds (`PublicRelease=true`) ship with the proof log off; builds from source keep it on.
- Publisher name Schattenwolf; packaging script and store texts added.

### Fix - bulk smelting follows the protection rules

- Shift/Ctrl bulk smelting and hold-Enter smelting now follow the protection rules of automatic smithing (locked, smithed by you,
  Fine or better, Max Smelt Value), not only the lock. A plain click is unchanged.

### Slice 20 - smithing while waiting, ore reserve

- New MCM group **Smithing while waiting** (all off by default): **Smith While Waiting** makes the smiths in your party refine
  automatically every in-game hour while you wait in a town, with the same plan as the Auto key and the stamina they have at that moment.
  Towns only (castles, villages and besieged towns are skipped, as is any hour with an inventory or crafting screen open).
  **Also Smelt While Waiting** adds smelting (irreversible: the weapon is destroyed); off = refine only.
  **Keep Stamina for Manual Smithing** (0-100, default 0) leaves that much stamina per smith.
- The wait run is silent: one green summary line when the wait ends (bars per tier, weapons smelted, stamina spent), no per-hour
  messages. The proof log gets one `WAIT` line per working hour and a `WAIT-END` line (with skip counts); the `DAY` line counts the wait refines and smelts.
  Three failed hours in a row switch the wait run off until the next load. No save data.
- New MCM option **Ore Reserve** (Production, 0-200, default 0): automatic smithing and bulk refining never turn iron ore below it into bars.

### Slice 19 - adjustable refine targets

- Balanced Refining: once every tier is at its target, the surplus now goes to the tier with the fewest bars (relative to its
  target) instead of being pushed into the top tier, so a huge Thamaskene Steel stock no longer keeps growing while the lower tiers sit at the target.
- New MCM option **Tier Curve (% of lower tier)** (Production, 10-100, default 100): with Balanced Refining the target of
  tier t is `round(Target Bars per Tier x (p/100)^(t-1))`, so one slider shapes all six tiers (10 bars at 70 %: 10 / 7 / 5 / 3 / 2 / 2).
  100 keeps today's flat targets.
- New MCM option **Hardwood Reserve** (Production, 0-200, default 0): automatic refining and smelting, and the bulk refine
  steps (Shift, Ctrl, hold Enter), never take Hardwood below it when making charcoal. It wins over the Charcoal Reserve.
  "Refine missing" and a plain click are unchanged. The bulk stop message and the plan-gap texts name it.
- The proof log `RUN` line gains `curve=`, `woodres=` and `targets=<t1>/../<t6>`; the session header gains `curve` and `hardwood_reserve`.
- The two Travel options now say clearly that travel recovery is an addition of this mod (vanilla recovers only in settlements),
  that it is on by default, and that turning it off or lowering the rate makes smithing cost more effective stamina. Defaults and logic are unchanged.

### Slice 18 - hold Enter to repeat

- Holding **Enter** on the vanilla smithing screen repeats the main action of the current tab (Smelt, Refine, Smithing):
  the first repeat after 400 ms held, then one every 333 ms (about 3 per second), until the key is released or the next
  step is impossible. A shorter press stays exactly vanilla (one action on release); after a hold, vanilla's own release
  action is suppressed so a hold never adds an unchecked extra action.
- Smelt and refine repeats reuse the Slice 16 checks: selected item kind only, protected items skipped, stamina, materials and
  the charcoal reserve; smelting asks the Slice 16 once-per-session question first.
- Crafting repeats the current design and confirms every result popup automatically (vanilla's generated name). It asks
  once per game session, stops on materials or stamina, and stops after an order is completed, leaving that order's result
  popup open so the reward stays visible. The charcoal reserve does
  not apply to crafting. Shift/Ctrl never apply to crafting.
- Questions are shown only after Enter is released (an inquiry accepts on the Enter release).
- New MCM option **Hold Enter to repeat** (General, default on, EN/DE); the CONFIG proof line gets `hold_enter`.
- The proof log gets one `HOLD` line per run (`action`, `item`/`recipe`/`design`, `done`, `stop`, `stamina`).
- Implemented with a UIExtenderEx mixin and the submodule's application tick; no Harmony.

### Slice 17 - what this design is missing, and "Refine missing"

- On the forging tab, a line above the material bar names what the current design needs beyond your stock
  (*Missing for this design: 2 Wrought Iron, 1 Charcoal*, English and German). It is hidden when nothing is
  missing and updates with the design and the stock. When refining cannot cover it, the line says why in a short
  clause (*needs 2 more Hardwood*, *no smith has stamina left*).
- New **Refine missing** button next to it: plans and runs exactly the refine steps that cover the missing
  materials (Crude Iron to Wrought Iron, charcoal from Hardwood, recursively) with your smiths, by the same
  routing as the automatic run; it refines nothing beyond the need. It keeps the charcoal reserve while Hardwood
  and stamina can cover the need and uses it only for the rest: the tooltip says how much, and the first such click per session asks once. Disabled, with the reason, when it cannot be covered.
- Proof log: `RUN source=design-missing need=Iron2:2 ... reserve=5`, `REFINE ... why=design need=Iron2:2`,
  `RUN-END`, and one `UI button=smithingsuite_refine_missing` line per click.

### Slice 16 - Shift / Ctrl on the smelt and refine button

- On the vanilla smithing screen's **Smelt** and **Refine** tabs the main action button now repeats with a modifier:
  **Shift** = up to 5 times, **Ctrl** = as many as possible. A plain click is exactly vanilla (one action). The Smithing
  (forging) tab is not affected. Every repetition goes through the same vanilla path as a single click and is checked
  first (stamina, materials, items left); the first impossible step ends the run. A tooltip on the button says so (EN/DE).
- Bulk smelting repeats the selected item kind only, never touches a protected item (locked, smithed by you, Fine or better,
  or worth Max Smelt Value or more), and asks once per game session
  ("Smelt 7 items: 3x ..., 4x ...? Locked and protected items are skipped.") before the first Shift/Ctrl smelt. Refining asks nothing.
- Bulk steps keep the **charcoal reserve** (MCM "Charcoal reserve"): a Shift/Ctrl smelt or charcoal-consuming refine stops
  (`stop=reserve`) instead of taking charcoal below it. A plain click stays exactly vanilla and may use the last charcoal.
- The proof log gets one `BULK` line per bulk action (`action`, `mode`, `asked`, `done`, `stop`, `stamina`).
- Implemented with a UIExtenderEx mixin and prefab patches on `CraftingVM`; no Harmony.

### Slice 15 - balanced refining and a charcoal reserve

- **Balanced refining** (new MCM switch in Production, default on): automatic refining first raises the lowest
  iron tier that is below its target, so the whole chain (Crude Iron to Thamaskene Steel) stays stocked for
  crafting instead of everything being turned into the highest tier. A step never takes a tier below its target;
  it raises the input tier first. Once every tier is at its target, the surplus is refined upward as before.
  Switch it off for the old behaviour (highest tier first).
- **Target Bars per Tier** (0-100, default 10) sets that target.
- **Charcoal Reserve** (0-50, default 5): automatic smelting and refining never take charcoal below it, and
  Hardwood is refined into charcoal up to it first. This ends runs that used the last charcoal and left nothing
  to craft with. 0 restores making charcoal only when a step needs it.
- Proof log: every `REFINE` line says why (`why=fill tier=Iron2 have=3 target=10`, `why=surplus`, `why=highest`,
  `why=charcoal reserve=5`); the `RUN` line carries `goal=`, `target=` and `reserve=`; `CONFIG` lists the settings.

### Privacy

- Error stack traces in the log no longer contain the build PC's folder paths: the shipped DLL and PDB map the
  source folder to `SmithingSuite` (checked by `tests/Check-NoUserPaths.ps1`).

### Advisor polish

- The Crafting Advisor popup has a Close button at the bottom (the corner X stays).
- Advisor values read at a glance: whole numbers without ".0", the sale value as whole gold with its unit
  ("625 gold"), numbers formatted for the game language.

### Slice 11 - proof log

- **Proof log** (new MCM switch in General, default on): short `[PROOF]` lines show from the log alone what the mod
  decided and did - `RUN`, `SMELT`, `REFINE`, `RUN-END` (with changed materials or the reason nothing ran),
  and one `DAY` line per in-game day with activity, which now also carries the stamina recovered while travelling
  (the hourly travel line of the verbose log is gone). Independent of Verbose Logging.
- The session header now names the build commit and the logging state and is followed by a `CONFIG` line with every
  setting: `SmithingSuite 1.0.0 commit=abc1234 proof=on verbose=off UIExtenderEx=ok`. The commit is embedded at
  build time ("unknown" without git).

### Slice 10 - crafting-screen entry and layout

- **Smelt and refine automatically**: the town menu has one entry, directly after "Enter smithy". One click
  runs the plan the overview shows, keeps the weapon stacks you left out there, and reports one line per
  smith (and a line when the game refused part of the plan or when everything is left out).
- **Smithy overview button** on the crafting screen opens the overview window over it; closing it refreshes
  stock, stamina and the lists of the crafting screen. The town entry "Plan smithing..." is gone.
- Overview polish: phases are numbered only when shown, the refine gap names the charcoal stamina and no longer falls back to a vague line under a filled plan, stamina has a unit, and the run summary in the chat uses vanilla's green and points to the overview.
- Overview layout reworked: protected stacks collapsed by default, charcoal preparation shown as a
  subordinate row, identical plan steps folded into one row, assignment-only reasons hidden when the party
  has one smith, unchanged material rows dimmed.
- **Smelting share slider** in the overview (0-100 %, live value while dragging, same setting as the mod
  options, saved when the window closes).
- Left-out stacks now last for the campaign session and also apply to the one-click option.
- Slider handle and fill now line up with the track (an in-game check covers min, mid and max). The one-click
  option only says "all left out" when that is really why nothing ran, not when stamina or materials are short.
- The log now gets one line at every campaign start, even with Verbose Logging off (extended in Slice 11).
- **Crafting advisor buttons fixed**: Suggest, Apply, close and the context button did nothing since the advisor
  slice because their command methods lacked `[DataSourceMethod]`; a test now guards this and typos in the
  fragment prefabs.
- Without UIExtenderEx the mod says so once per campaign in the chat (overview button and advisor are off).
- German texts for all of the above.

### Changed

- The town menu has one Smithing Suite entry, "Plan smithing...", directly after "Enter smithy".
  The one-click option "Smelt and refine at the smithy" is removed; smelting and refining now run
  from the overview window. (Superseded by Slice 10 above.)
- Smithy overview: "Re-plan" is now "Refresh", "Execute plan" is now "Smelt and refine now", and the
  smelt reason "Nobody in the party has the fitting perk" reads "Any smith - nobody has a smelting perk".

### Added

- Smithy overview: a line under the title says that the plan is made automatically; when a phase has
  nothing to do, up to three lines say why with the real numbers; each weapon stack has a checkbox
  to leave it out of the plan (the plan is rebuilt, left-out stacks are listed under "Left out",
  nothing is saved); tooltips on the smith rows, the smelt share, the checkboxes and Refresh.
- Smithy overview window (town option "Plan smithing..."): shows the planned run per smith with
  stamina now and after, every smelt and refine with its reason, the material table before and
  after, and the protected stacks with their reason. Execute asks for confirmation and runs exactly
  the shown plan; a changed inventory executes nothing and re-plans.
- Crafting advisor: an Apply button sets the suggested pieces and part sizes on your design. It
  costs nothing, and one Undo restores your previous design. When Apply is not possible (no
  suggestion yet, another weapon type or smith, design already matches) the button is greyed out
  and its tooltip says why.
- German translation of all texts.

### Fixed

- Crafting advisor: it now searches designs within the selected smith's crafting skill (the
  difficulty vanilla crafts without a quality penalty) instead of the fixed maximum 300, says so
  when no design from the unlocked parts fits, and re-scores when you switch smith. Part sizes are
  searched in the vanilla slider range 90-110 % instead of 80-120 %.
- **Smelting now costs charcoal, as in the vanilla smithy.** Every smelt uses one charcoal (the
  game's own smelting output). Before, the mod smelted without charcoal: one run smelted 130 weapons
  with 2 charcoal in stock. Now a run first refines hardwood into charcoal and smelts at most as many
  weapons as the charcoal allows. Expect fewer smelts per run than before.
- Protected weapons are no longer smelted: stacks locked in the inventory (as before), weapons you
  smithed yourself, and weapons of Fine, Masterwork or Legendary quality. Smelting now targets the
  exact stack it planned, so a Fine copy of an item is no longer picked instead of a plain one.
- The "Smelt and refine at the smithy" town menu option now sits directly after "Enter smithy".
  It used to land near the top of the menu because it was registered before the game had built
  the town menu.

### Added

- **Perk-aware refining.** Charcoal is made by the smith with the best charcoal yield (Efficient
  Charcoal Maker), ore by the one with the best iron yield, and ties go to the cheaper refiner. Each
  planned refine records why it went to that smith (shown in the verbose log).
- **Second smelting pass.** Stamina left over after refining is used for more smelting, as far as
  charcoal allows. Refining no longer turns hardwood into charcoal that nothing in the run uses.
- MCM setting **Max Smelt Value** (Production, 0 = off): weapons worth this much or more are never
  smelted.
- In-game test scenarios SM-4 (charcoal limit) and SM-5 (smelt guards) for the test rig.
- Crafting advisor: suggestions name the pieces ("Blade Falchion") instead of internal ids, and show
  "difficulty D / skill S" for the selected smith.

### Changed

- **Smelt Stamina Share 0 now turns smelting off completely**, including the new second pass.
- The run posts one "smelted" and one "refined" message with the run totals instead of one per
  phase. Charcoal made for smelting counts as refining.
- The verbose log names smelted stacks as `Name / Modifier (item_id / modifier_id)`.

- Errors and caught exceptions are now always written to `smithingsuite.log`, tagged `[ERROR]`,
  even with Verbose Logging off. Previously a failure left no trace unless verbose logging was on.
  Informational and trace lines, including expected fallbacks such as an unknown crafting
  template from another mod, are still written only in verbose mode.
- A failure in the hourly travel stamina recovery is now logged once per campaign load with an
  `[ERROR]` tag instead of being swallowed silently. The campaign tick itself is still never
  interrupted.
- The module now declares Bannerlord v1.5.7 as the dependent game version in `SubModule.xml`.

### Known issues

- The crafting advisor popup has never been confirmed on screen in-game. Production automation
  (smelting and refining) has been verified in-game; the advisor has not.

## [1.0.0]

Initial version.

### Added

- **Automatic smelting and refining.** A single town menu option smelts and refines across every
  smith in the party, the way you would by hand, but faster — never cheaper. It calls the game's
  own smelting/refining operations in a loop and stops when a smith's crafting stamina runs out.
- **Perk-aware routing.** Smelting prefers items whose crafting template still has unopened parts,
  and routes that work to smiths with the `CuriousSmelter` perk; bulk smelting and refining prefer
  `PracticalSmelter` / `PracticalRefiner` smiths, whose lower stamina cost yields more actions.
- **Phase stamina budget.** Smelting and refining each get a configurable share of a smith's
  stamina (50/50 by default) so refining is no longer starved by smelting spending it all first.
- **Optional travel stamina recovery.** Crafting stamina can recover while the party travels
  between settlements, not only while parked in one — vanilla only recovers stamina in a
  settlement. Off by a single switch; the rate mirrors vanilla's own formula.
- **Crafting advisor (unverified in-game).** An inline popup in the vanilla crafting screen scores
  the current weapon design on named, explained axes — effective damage against representative
  armour tiers, attack speed, reach, handling, and sale value as its own axis — and can suggest a
  better combination of pieces and part scales within the weapon form already chosen. Damage
  numbers come from the game's own armour-penetration formula, not community guesswork; only the
  weighting between axes is opinion, and it is exposed as tunable settings that say so.
- **MCM v5 settings**, organised into General (logging), Production (smelt/refine stamina split),
  Travel (recovery toggle and rate), and Advisor (axis weights, evaluation budget) groups.
- **Verbose logging**, off by default, writable to
  `Documents\Mount and Blade II Bannerlord\SmithingSuite\smithingsuite.log` when enabled in MCM.

### Save safety

Nothing is persisted in the save. Uninstalling has one lasting side effect: heroes keep whatever
crafting stamina they recovered while travelling; vanilla simply stops topping it up outside
settlements from then on.
