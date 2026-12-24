# Bannerlord Smithing Suite

Less clicking at the anvil. Your smiths smelt and refine in one go, for the same stamina and charcoal as in vanilla.

- One click in town puts every smith to work
- A smithy overview previews the whole run
- Locked, not-for-sale, Masterwork or better and self-smithed weapons are never smelted automatically (quality and self-smithed are options)
- Refine exactly what your current design is missing
- A crafting advisor suggests parts; Shift, Ctrl or held Enter repeat actions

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

It never smelts a stack you locked in the inventory or a weapon merchants do not sell (tournament prizes, noble
swords). By default it also keeps weapons you smithed yourself and anything of Masterwork quality or better; both are
mod options. An optional value limit protects more expensive weapons as well.

**One click.** The town menu has one Smithing Suite entry, *Smelt and refine automatically*, directly after
*Enter smithy*. It runs the same plan the overview shows, with the weapon stacks you left out there kept,
and reports one line per smith.

**A smithy overview.** The crafting screen (*Enter smithy*) has a *Smithy overview* button. It opens a window that shows the whole run before anything happens, and says what it does:
the plan is made automatically from your party's inventory and each smith's stamina. It lists every
smith's stamina now and after, each planned smelt and refine with the reason it was chosen, the nine
materials before and after, and the stacks that are protected and why. When a phase has nothing to
do, up to three lines say why with the real numbers (for example the Hardwood a missing charcoal
would take). Untick a weapon stack to keep it: the plan is rebuilt without it, the freed stamina goes
to other work, and the stack is listed under *Left out* until you tick it again. This lasts until you
load or start a campaign and also applies to *Smelt and refine automatically*; lock a stack in the
inventory to protect it permanently. A slider sets the share of stamina spent on smelting first (the
same setting as in the mod options). *Refresh* reads the
inventory and stamina again; *Smelt and refine now* asks once (smelting cannot be undone) and then
runs exactly that plan. If the inventory changed in the meantime, nothing runs and the window shows
the new plan.

**What this design is missing.** On the forging tab, when the current design needs more of a material than
the party holds, one line above the material bar says so (*Missing for this design: 2 Wrought Iron, 1 Charcoal*),
with a short reason when it cannot be covered (*needs 2 more Hardwood*, *no smith has stamina left*). The
*Refine missing* button next to it refines exactly that and nothing more, with your smiths' stamina (best
yield, then lowest cost, then party order; Crude Iron to Wrought Iron needs Crude Iron and charcoal, charcoal
comes from Hardwood). It keeps the charcoal reserve while Hardwood and stamina can cover the need and uses it only for the rest: the tooltip then says how much (*Uses 2 of your 5
reserve charcoal*), and the first such click per session asks once. Needs UIExtenderEx.

**A crafting advisor.** Two buttons under Undo and Redo on the forging tab. The star shield searches your unlocked parts
for the best design of the weapon you chose, within the smith's skill if possible, and sets it in one click; Undo brings
your design back and nothing is spent. With a crafting order active it only sets designs that fill the order. It turns grey
once nothing better is found.

The search runs a few milliseconds per frame, highest part tier first; the progress and the best score so far stand
under the buttons, and a second click, closing the screen, switching to smelting or refining, crafting, or changing the
weapon, order or rating cancels it. How thorough it is depends on how many parts you have unlocked: up to 100,000 combinations of parts and sizes are all
tried; up to 100,000 combinations of parts are all tried at normal size, and sizes are then tuned for the best 24;
above that (a sword with most parts unlocked) it searches only the most promising combinations and can miss the best
one. Results are kept in `advisor-cache.txt` next to the proof log (not in the save) and searched again only when
your unlocked parts, the smith's skill, the weights or what the order asks for change. Its tooltip shows the combat score, the best attack, the damage against light, medium and
heavy armour and the sale value of the design on screen. The second button switches the rating between fighting on foot and
mounted.

**Shift / Ctrl on the smelt and refine button.** On the vanilla *Smelt* and *Refine* tabs, hold **Shift** while clicking the
main button to repeat it up to 5 times, or **Ctrl** to repeat it as long as it is possible (stamina, materials, items left). A plain
click stays exactly vanilla, and the forging tab is untouched. Bulk smelting takes only the selected kind of weapon and
follows the protection rules of automatic smithing: it never takes locked weapons, weapons unticked in the Smithy overview, weapons merchants do not sell, weapons protected by the quality or own-weapons
option, or ones worth Max Smelt Value or more (with such a weapon selected it does nothing; a plain click still
smelts it). It asks once per game session before the first bulk smelt; refining asks
nothing. Bulk steps keep the charcoal reserve from the mod options (a plain click does not). Hover the button for the hint.

**Hold Enter to repeat.** On the smithing screen, hold **Enter** to keep smelting, refining or crafting: after about 0.4
seconds the current action repeats about 3 times per second until you let go or the next step is no longer possible
(materials, stamina, items left, charcoal reserve for smelting and refining, a completed order). A short press stays exactly
one vanilla action. Crafting repeats the current design, confirms each result automatically (the weapon keeps its generated
name) and asks once per game session; smelting uses the same once-per-session question and the same protection rules as Shift/Ctrl. The main button looks
disabled while Enter is held. Switch it off with the mod option "Hold Enter to repeat" (General).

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
(speed vs reach vs damage) is opinion, and it is exposed as tunable settings that say so.

The combat score makes the axes comparable first: damage, speed, reach and handling each count as a
share of a strong value for that weapon class (the 95th percentile of the game's weapons of the class,
your own forgings left out), and the score is the weighted average of those shares in percent.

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

Configured via MCM, in five groups: **General** switches the proof log (off by default in released builds, on in builds from source) and the verbose developer log on or off. **Production**
controls how a smith's crafting stamina is split between smelting and refining, an optional
value limit above which weapons are never smelted (0 = off), and how refining is balanced
(see the table below). **Travel** toggles
optional stamina recovery while the party travels, and its rate relative to resting. **Advisor**
exposes the axis weights (damage, speed, reach and handling, on foot and mounted) and how many milliseconds per frame
a running search may use — these weights are a labelled opinion, not engine truth. **Smithing while waiting** (off by default, see below) lets
your smiths work during "Wait here for some time".

| Production setting | Default | Range | Effect |
| --- | --- | --- | --- |
| Smelt Stamina Share | 50 | 0-100 | Share of each smith's stamina spent on smelting first; 0 turns smelting off. |
| Protect from smelting by quality | Masterwork or better | Fine or better / Masterwork or better / Legendary only / None | Weapons of this quality or better are never smelted by the mod. Up to version 1.0.0 this was fixed at Fine or better. Smelting cannot be undone. |
| Keep my own crafted weapons | on | on / off | On: weapons you smithed yourself are never smelted by the mod. Off: they are treated like other weapons. |
| Max Smelt Value | 0 | 0-100000 | Weapons worth this much or more are never smelted by the mod (a plain vanilla click is unaffected); 0 = off. |
| Balanced Refining | on | on / off | On: raise the lowest iron tier below its target first, then give the surplus to the tier with the fewest bars (relative to its target). Off: highest tier first. |
| Target Bars per Tier | 10 | 0-100 | Bars of each iron tier (Iron1 to Iron6) Balanced Refining aims for; no step takes a tier below it. |
| Charcoal Reserve | 5 | 0-50 | Charcoal automatic smelting and refining always leave in stock (both refine modes); Hardwood is refined up to it first. 0 = make charcoal only when needed. |
| Tier Curve (% of lower tier) | 100 | 10-100 | With Balanced Refining: each tier's target is this percent of the tier below it (target of tier t = round(Target Bars x (p/100)^(t-1))). 100 = every tier at the same target; 10 target bars at 70 give 10 / 7 / 5 / 3 / 2 / 2. |
| Hardwood Reserve | 0 | 0-200 | Hardwood that automatic smelting and refining and bulk refining (Shift, Ctrl, hold Enter) never turn into charcoal. It wins over the Charcoal Reserve. "Refine missing" and a plain click ignore it. 0 = off. |
| Ore Reserve | 0 | 0-200 | Iron ore that automatic smithing (Auto key, smithing while waiting) and bulk refining never turn into bars, so you keep it for crafting. 0 = off. |

**Travel recovery is a mod addition.** Vanilla only recovers crafting stamina inside settlements; this mod also recovers it while the
party travels (on by default, rate 1.0 = the settlement rate). Turn **Recover Stamina While Travelling** off, or lower **Travel Recovery
Rate**, to make smithing cost more effective stamina. In test runs about 70 % of the stamina spent on smithing came back while travelling.

### Smithing while waiting

Off by default. Switch it on in the game: the "Wait here for some time" menu of a town has the entry **Smithing while
waiting: on/off** and, while it is on, **Also smelt weapons: on/off**. Both change the same settings as the MCM page, are
saved, and count from the next hourly tick. Switching smithing on there always starts with smelting off, even if it
was on before: smelting cannot be undone, so it needs its own click. With **Smith While Waiting** on, every in-game hour of "Wait here for some time" in a **town** the smiths in your
party run the same plan as the Auto key with the stamina they have at that moment, so you no longer have to stop waiting to
spend it. Castles and villages are out, and so are besieged towns and any hour while an inventory or crafting screen is open.
The run is silent: no message per hour, no per-action proof lines; when the wait ends you get one green line with the totals
(bars refined per tier, weapons smelted, stamina spent), and the proof log gets one `WAIT` line per working hour plus one `WAIT-END` line.

| Waiting setting | Default | Range | Effect |
| --- | --- | --- | --- |
| Smith While Waiting | off | on / off | Turns the wait run on. |
| Also Smelt While Waiting | off | on / off | Off: refine only. On: the wait run also smelts weapons with the Auto key's rules. **Smelting is irreversible** (the weapon is destroyed for its materials) and the weapons you left out in the Smithy overview are forgotten after every load, so unattended smelting needs care. |
| Keep Stamina for Manual Smithing | 0 | 0-100 | Crafting stamina each smith keeps back during the wait run, so you can still smith by hand afterwards. |

Refining over many unattended hours consumes ore, Hardwood and charcoal; the **Hardwood Reserve**, **Charcoal Reserve** and **Ore Reserve**
(default 0 = off) keep material back for crafting. If the wait run fails three hours in a row it switches itself off until the next load.

By design, Balanced Refining does not raise a tier whose input tier sits exactly at its target when there is no ore (or other
raw material) to raise that input tier from: taking the input below its target would just move the shortage.

## Logs

The mod writes `smithingsuite.log` to `Documents\Mount and Blade II Bannerlord\SmithingSuite` (5 MB, then
rotated to `.old`). Errors (`[ERROR]`) and a session header are always written, the header followed by a
`CONFIG` line with every setting:

```
[08:00:00.000] SmithingSuite 1.0.0 commit=abc1234 proof=on verbose=off UIExtenderEx=ok
[08:00:00.001] [PROOF] CONFIG proof=on verbose=off smelt_share=50 ...
```

With **Proof log** on, one short `[PROOF] TAG key=value` line is added per decision or result, so a log shows
what worked: `SMELT-RULES` (the two smelt protection options in effect, `protect_quality=` and `keep_crafted=`,
also part of `CONFIG`; written again when one of them changes), `RUN` (start of a run: source - `menu-auto`, `window` or `design-missing` -, settlement, share, smiths with stamina, left-out stacks, refine goal, target and reserve), `SMELT` /
`REFINE` (per smith and item or recipe, `x=N`, stamina before->after, and `why=` the planner chose it), `RUN-END` (counts, stamina spent,
changed materials, a stable `reason=` code - `stale`, `nothing`, `left-out`, `refused`, `failed`, `aborted` - and
the text the player saw; a run that threw says `aborted=yes` with the actions done before the failure and the
measured material change), `UI`, `SLIDER`, `ADVISOR` (clicks; per search its start with combination count, method and why nothing was cached, then `finished` with
ratings and time, `cancelled` with the reason, or `cache_hit`; the search result and the design set; a button line says `result=clicked`,
the window's own `opened` line proves it opened) and `DAY` (once per in-game day with activity: the campaign
date it closes as `day=Y<year>-S<season>-D<day>`, runs, smelts, refines, stamina, travel recovery, material
change). A build with uncommitted edits shows `commit=<hash>-dirty` in the session header. Only game
data appears in it - no file paths and no user or machine names. **Verbose Logging** adds the developer trace.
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
