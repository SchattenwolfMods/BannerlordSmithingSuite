# Bannerlord Smithing Suite

Less clicking at the anvil. Your smiths smelt and refine in one go, for the same stamina and charcoal as in vanilla.

- One click in town puts every smith to work
- A smithy overview previews the whole run
- Locked, not-for-sale and expensive weapons (above your value limit) are never smelted automatically; everything else may be smelted
- Refine exactly what your current design is missing
- A crafting advisor suggests parts; Shift or Ctrl repeat smelting and refining, held Enter repeats forging

**Needs:** Bannerlord 1.5.7, Harmony, ButterLib, UIExtenderEx, Mod Configuration Menu v5.

**Good to know**

- Stamina also recovers while travelling; one switch turns that off.
- Not tested without War Sails.
- Removing it mid-campaign was only checked in the code, so keep a backup save.

The details follow below.

## What it does

**Production automation.** From the town menu entry *Smelt and refine automatically* (or the overview window), the mod smelts and refines
across every smith in your party — cycling through them the way you would by hand, routing work by their perks, and stopping
when their crafting stamina runs out. Each smelt costs one charcoal, as in the vanilla smithy: the
run first refines hardwood into charcoal (by the smith with the best charcoal yield) and never smelts
more than the charcoal allows. Stamina left after refining goes into a second smelting pass.

It never smelts a stack you locked in the inventory, a weapon merchants do not sell (tournament prizes, noble
swords) or a weapon worth more than **Max Smelt Value** (default 10000, base value; looted and self-smithed alike).
Every other weapon may be smelted, whatever its quality, and smelting cannot be undone.

**One click.** The town menu has one Smithing Suite entry, *Smelt and refine automatically*, directly after
*Enter smithy*. It runs the same plan the overview shows, with the weapon stacks you left out there kept, without
asking first, and reports the whole run in one chat line.

**A smithy overview.** The crafting screen (*Enter smithy*) has a *Smithy overview* button. It opens a window that shows
the whole run before anything happens, and says what it does: the plan is made automatically from your party's inventory
and each smith's stamina. It lists every smith's stamina now and after, the planned smelts and refines of the selected
smith, the nine materials before and after, and how many of your weapons are protected. When something limits the plan,
one line says why with the real numbers (for example the Hardwood a missing charcoal would take). Untick a weapon stack
to keep it: the plan is rebuilt without it, the freed stamina goes to other work, and the stack is listed under
*Left out* until you tick it again. This lasts until you load or start a campaign and also applies to *Smelt and refine
automatically*; lock a stack in the inventory to protect it permanently. A slider sets the share of stamina spent on
smelting first; it is saved when you close the window. *Smelt and refine now* runs exactly the shown plan. When the plan
smelts something it first asks yes or no (smelting cannot be undone); a plan that only refines runs at once. If the
inventory changed in the meantime, nothing runs and the window shows the new plan.

**What this design is missing.** On the forging tab, when the current design needs more of a material than
the party holds, one line above the material bar says so (*Missing for this design: 2 Wrought Iron, 1 Charcoal*),
with a short reason when it cannot be covered (*needs 2 more Hardwood*, *no smith has stamina left*). The
*Refine missing* button next to it refines exactly that and nothing more, with your smiths' stamina (best
yield, then lowest cost, then party order; Crude Iron to Wrought Iron needs Crude Iron and charcoal, charcoal
comes from Hardwood). It keeps the charcoal reserve while Hardwood and stamina can cover the need and uses it only for the rest: the tooltip then says how much (*Uses 2 of your 5
reserve charcoal*), and the first such click per session asks once. Needs UIExtenderEx.

**A crafting advisor.** Two buttons under Undo and Redo on the forging tab. The star shield searches your unlocked parts
for the best design of the weapon you chose and sets it in one click; Undo brings your design back and nothing is spent.
With a crafting order active it only sets designs that fill the order. It turns grey once nothing better is found.

For a crafting order, designs up to the smith's crafting skill come first; if none of them fills the order, the least
difficult one that does is set and the chat names the skill it needs.

In free crafting the smith's skill does not limit the choice by default. Tick **Craftable only** below the buttons to leave out designs
harder than the smith's crafting skill, the game's limit for smithing without penalty (perks do not move it). Quality
still varies by chance: a design right at the limit comes out Poor or Inferior about one time in four without perks.
If nothing fits, the advisor says so and leaves your design alone. The checkbox is remembered.

The search runs a few milliseconds per frame, highest part tier first; the progress stands under the buttons, and a
second click, closing the screen, switching to smelting or refining, crafting, or changing the weapon, order or rating
cancels it. How thorough it is depends on how many parts you have unlocked: up to 100,000 combinations of parts and
sizes are all tried; up to 100,000 combinations of parts are all tried at normal size, and sizes are then tuned for the
best 24; above that (a sword with most parts unlocked) it searches only the most promising combinations and can miss the
best one. Results are kept in `advisor-cache.txt` next to the proof log (not in the save) and searched again only when
your unlocked parts, the weights, the checkbox (when ticked or for an order, also the smith's skill) or what the order
asks for change.
A button's tooltip says in one sentence what a click does, or why the button is off. The second button switches the
rating between fighting on foot and mounted.

**Shift / Ctrl on the smelt and refine button.** On the vanilla *Smelt* and *Refine* tabs, hold **Shift** while clicking the
main button to repeat it up to 5 times, or **Ctrl** to repeat it as long as it is possible (stamina, materials, items left). A plain
click stays exactly vanilla, and the forging tab is untouched. Bulk smelting takes only the selected kind of weapon and
follows the protection rules of automatic smithing: it never takes locked weapons, weapons unticked in the Smithy overview,
weapons merchants do not sell, or ones worth more than Max Smelt Value (with such a weapon selected it does nothing; a
plain click still smelts it). It asks once per game session before the first bulk smelt; refining asks
nothing. Bulk steps keep the charcoal reserve from the settings file (a plain click does not). Hover the button for the hint.

**Hold Enter to keep forging.** On the forging tab, hold **Enter**: after about 0.4 seconds crafting repeats about
3 times per second until you let go or the next step is no longer possible (materials, stamina, a completed order). A
short press stays exactly one vanilla action. Crafting repeats the current design, confirms each result automatically
(the weapon keeps its generated name) and asks once per game session. The main button looks disabled while Enter is
held. Smelting and refining do not repeat on Enter; use Shift or Ctrl there. Switch it off with `HoldEnterRepeat` in the
settings file.

The overview button, the advisor, Shift/Ctrl bulk actions and hold Enter need UIExtenderEx; without it the mod says so
once in the chat and the town option keeps working.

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
(speed vs reach vs damage) is opinion, and it is exposed as tunable weights in the settings file.

The combat score makes the axes comparable first: damage, speed, reach and handling each count as a
share of a strong value for that weapon class (the 95th percentile of the game's weapons of the class,
your own forgings left out), and the score is the weighted average of those shares in percent. Among
designs at most half a point behind the best one found, the advisor takes the most valuable; that one can
be harder to forge, which lowers the odds of a good quality.

## Requirements

- Mount & Blade II: Bannerlord v1.5.7 (built and tested with War Sails; not tested without)
- Harmony, ButterLib and UIExtenderEx, which Mod Configuration Menu depends on
- [Mod Configuration Menu v5](https://steamcommunity.com/sharedfiles/filedetails/?id=2859238197) (required)
- [UIExtenderEx](https://steamcommunity.com/sharedfiles/filedetails/?id=2859222409) (optional — the
  crafting-screen features need it: overview button, advisor, Shift/Ctrl bulk and hold Enter; the town option works without it)

## Installation

Download Smithing Suite from [Nexus Mods](https://www.nexusmods.com/mountandblade2bannerlord/mods/15809).
It is not on the Steam Workshop yet. To build from source instead, see [CONTRIBUTING.md](CONTRIBUTING.md);
store texts and images are in [docs/release/](docs/release/).

## Settings

The mod options page (MCM) holds the two settings you may want to change during a campaign:

| Mod option | Default | Range | Effect |
| --- | --- | --- | --- |
| Max Smelt Value | 10000 | 0-100000 | Weapons worth more than this (base value; your own work counts like loot) are never smelted by the mod (a plain vanilla click is unaffected). Everything else may be smelted, which cannot be undone. 0 = no value limit. |
| Recover Stamina While Travelling | on | on / off | Heroes in your party recover crafting stamina between settlements too. |

**Travel recovery is a mod addition.** Vanilla only recovers crafting stamina inside settlements; this mod also recovers it while the
party travels (rate 1.0 = the settlement rate). Turn **Recover Stamina While Travelling** off, or lower `TravelStaminaMultiplier`,
to make smithing cost more effective stamina. In test runs about 70 % of the stamina spent on smithing came back while travelling.

### Settings file

Fine tuning lives in `Documents\Mount and Blade II Bannerlord\Configs\SchattenwolfMods\SmithingSuite.json`. The mod creates it
at the first start, with every key and a comment in the game's language, and never changes it afterwards; changes apply after a
restart of the game. Values you saved in the mod options of an earlier version are taken over once; a stored Max Smelt Value
of 0, the old default, is set to 10000 once, with a chat line. If the file cannot be read, the defaults apply, the chat names
the file and nothing is smelted or refined automatically. The same pause applies when a value that holds back materials or
stamina (`CharcoalReserve`, `HardwoodReserve`, `OreReserve`, `SmeltStaminaSharePercent`, `WaitSmithingKeepStamina`) is not
valid; every invalid value is named in the chat. Paused means that the town option, the overview, smithing while waiting and
*Refine missing* do nothing. Clicks in the vanilla smithy, Shift and Ctrl included, keep working, with the default in place of a
value that could not be read. What you set with the overview slider or in the town wait menu is stored separately in
`SmithingSuite.ingame.json`.

| Key | Default | Range | Effect |
| --- | --- | --- | --- |
| `RefineBalanced` | true | true / false | true: raise the lowest iron tier below its target first, then give the surplus to the tier with the fewest bars (relative to its target). false: highest tier first. |
| `TargetBarsPerTier` | 10 | 0-100 | Bars of each iron tier (Iron1 to Iron6) balanced refining aims for; no step takes a tier below it. |
| `TierCurvePercent` | 100 | 10-100 | With balanced refining: each tier's target is this percent of the tier below it (target of tier t = round(TargetBarsPerTier x (p/100)^(t-1))). 100 = every tier at the same target; 10 target bars at 70 give 10 / 7 / 5 / 3 / 2 / 2. |
| `CharcoalReserve` | 5 | 0-50 | Charcoal automatic smelting and refining always leave in stock (both refine modes); Hardwood is refined up to it first. 0 = make charcoal only when needed. |
| `HardwoodReserve` | 0 | 0-200 | Hardwood that automatic smelting and refining and bulk refining (Shift, Ctrl) never turn into charcoal. It wins over the charcoal reserve. "Refine missing" and a plain click ignore it. 0 = off. |
| `OreReserve` | 0 | 0-200 | Iron ore that automatic smithing (town option, smithing while waiting) and bulk refining never turn into bars, so you keep it for crafting. 0 = off. |
| `TravelStaminaMultiplier` | 1.0 | 0-2 | Stamina recovered while travelling, compared with resting in a town. |
| `WaitSmithingKeepStamina` | 0 | 0-100 | Crafting stamina each smith keeps back while smithing during a wait, so you can still smith by hand afterwards. |
| `HoldEnterRepeat` | true | true / false | Holding Enter repeats forging. |
| `AdvisorFrameBudgetMs` | 8 | 2-30 | Milliseconds per frame the design search may use. |
| `OnFootEffectiveDamageWeight`, `OnFootAttackSpeedWeight`, `OnFootReachWeight`, `OnFootHandlingWeight` | 1.0, 1.0, 0.2, 0.5 | 0-3 | How much damage, speed, reach and handling count in the on-foot rating. A labelled opinion, not engine truth. |
| `MountedEffectiveDamageWeight`, `MountedAttackSpeedWeight`, `MountedReachWeight`, `MountedHandlingWeight` | 1.0, 0.4, 0.6, 0.3 | 0-3 | The same for the mounted rating. |
| `VerboseLogging` | false | true / false | Detailed developer log. |
| `ProofLog` | false in released builds, true in builds from source | true / false | The short result lines in the log. |

### Smithing while waiting

Off by default. Switch it on in the game: the "Wait here for some time" menu of a town has the entry **Smithing while
waiting: on/off** and, while it is on, **Also smelt weapons: on/off**. Both are saved and count from the next hourly tick.
Switching smithing on there always starts with smelting off, even if it was on before: smelting cannot be undone, so it needs
its own click. With smithing while waiting on, every in-game hour of "Wait here for some time" in a **town** the smiths in your
party run the same plan as the town option with the stamina they have at that moment, so you no longer have to stop waiting to
spend it. Castles and villages are out, and so are besieged towns and any hour while an inventory or crafting screen is open.
The run is silent: no message per hour, no per-action proof lines; when the wait ends you get one green line with the totals
(refining steps, weapons smelted, stamina spent), and the proof log gets one `WAIT` line per working hour plus one `WAIT-END` line.

With **Also smelt weapons** off, the wait run only refines. With it on, it also smelts weapons by the same rules as the town
option. **Smelting is irreversible** (the weapon is destroyed for its materials) and the weapons you left out in the Smithy
overview are forgotten after every load, so unattended smelting needs care. Refining over many unattended hours consumes ore,
Hardwood and charcoal; `HardwoodReserve`, `CharcoalReserve` and `OreReserve` keep material back for crafting. If the wait run
fails three hours in a row it switches itself off until the next load.

By design, balanced refining does not raise a tier whose input tier sits exactly at its target when there is no ore (or other
raw material) to raise that input tier from: taking the input below its target would just move the shortage.

## Logs

The mod writes `smithingsuite.log` to `Documents\Mount and Blade II Bannerlord\SmithingSuite` (5 MB, then
rotated to `.old`). Errors (`[ERROR]`) and a session header are always written, the header followed by a
`CONFIG` line with every setting:

```
[08:00:00.000] SmithingSuite 1.0.0 commit=abc1234 proof=on verbose=off UIExtenderEx=ok
[08:00:00.001] [PROOF] CONFIG proof=on verbose=off smelt_share=50 ...
```

With `ProofLog` on, one short `[PROOF] TAG key=value` line is added per decision or result, so a log shows
what worked: `SMELT-RULES` (the smelt value limit in effect, `max_smelt_value=`, which `CONFIG` carries too;
written again when it changes), `RUN` (start of a run: source - `menu-auto`, `window` or `design-missing` -, settlement, share, smiths with stamina, left-out stacks, refine goal, target and reserve), `SMELT` /
`REFINE` (per smith and item or recipe, `x=N`, stamina before->after, and `why=` the planner chose it), `RUN-END` (counts, stamina spent,
changed materials, a stable `reason=` code - `stale`, `nothing`, `left-out`, `refused`, `failed`, `aborted` - and
the text the player saw; a run that threw says `aborted=yes` with the actions done before the failure and the
measured material change), `UI`, `SLIDER`, `ADVISOR` (clicks; per search its start with combination count, method and why nothing was cached, then `finished` with
ratings and time, `cancelled` with the reason, or `cache_hit`; the search result and the design set; a button line says `result=clicked`,
the window's own `opened` line proves it opened) and `DAY` (once per in-game day with activity: the campaign
date it closes as `day=Y<year>-S<season>-D<day>`, runs, smelts, refines, stamina, travel recovery, material
change). A build with uncommitted edits shows `commit=<hash>-dirty` in the session header. Only game
data appears in it - no file paths and no user or machine names. `VerboseLogging` adds the developer trace.
Please attach the log to a bug report.

## Save safety

No mod data is persisted in the save (the game only records an empty entry per campaign behavior). Checked in the
code, not by a load test. The one lasting side effect of removal: heroes keep whatever
crafting stamina they recovered while travelling; vanilla simply stops topping it up outside
settlements.

## Status

**In testing. Not released.** Production automation and the smithy overview window have been
verified in-game on the test rig; the advisor buttons have not yet. Expect rough edges.

## Design documents

The `docs/SPEC*.md` files record how the mod was designed, slice by slice — including the
decompiled engine anchors each decision rests on, and the corrections made when in-game testing
disproved an assumption.

## License

MIT — see [LICENSE](LICENSE).
