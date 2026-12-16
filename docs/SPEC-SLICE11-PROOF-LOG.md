# SPEC Slice 11 - Proof log (T-0648)

## Problem

the maintainer no longer tests details by hand: he plays, the coordinator reads the log afterwards and reports per
feature "proven / not seen / wrong". Today a session with default settings writes only errors (Verbose
Logging is off), so nothing can be proven. the maintainer: "lieber zu viele Logs schreiben ... als zu wenige", but
"nicht unnötig in die Länge ziehen, nur für sinnvolle Sachen, aber so viel, wie es hilft, die Features
nachzuvollziehen."

## Decisions (adopted per standing approval)

- D1 New MCM switch "Proof log" (General, default ON until the public release), separate from "Verbose
  Logging" (stays the developer trace, default off). Errors and the session header are always written.
- D2 Line format: `[HH:mm:ss.fff] [PROOF] <TAG> key=value ...` - one line per decision or result, grep-able by
  tag. No line for things that did not happen; no repeated lines (identical consecutive actions are one line
  with `xN`). Hero and item names are game data and allowed; no file paths, no Windows user, no Steam data.
- D3 Session header (always, replaces the T-0627 start line): version, commit (short hash embedded at build
  time as AssemblyInformationalVersion, "unknown" when git is not available), proof/verbose state,
  UIExtenderEx state, then one `CONFIG` line with every MCM value as key=value.
- D4 Tags and content:
  | Tag | When | Content |
  |---|---|---|
  | `RUN` | start of a run | source=menu-auto/window, town, share, smiths (name stamina/max), left-out stacks, goal=balanced/highest, target, reserve (Slice 15) |
  | `SMELT` | per smith and item | hero, item xN, stamina before->after |
  | `REFINE` | per smith and recipe | hero, recipe xN, stamina before->after, `why=` fill tier/have/target, surplus, highest or charcoal reserve (Slice 15; SMELT has none) |
  | `RUN-END` | end of a run | smelted/refined counts, stamina spent, changed materials before->after, refused/left-out note, or the reason nothing ran |
  | `UI` | overview open/close, every button click received | where opened (crafting button), button id, result (e.g. `ExecuteButton -> confirm shown`, `Toggle maul_x -> left out`) |
  | `SLIDER` | when the window closes with a changed share | share old->new, saved to MCM yes/no |
  | `ADVISOR` | popup open, suggest, apply, undo | best score/pieces, applied pieces, restored yes/no |
  | `TRAVEL` | not hourly - folded into `DAY` | |
  | `DAY` | daily tick, only if something happened that day | runs, smelts, refines, stamina spent, travel stamina recovered (heroes, total), material deltas |
  | `[ERROR]` | always | unchanged |
- D5 Size: existing 5 MB cap + `.old` rotation stays; a typical play hour should stay well under 100 KB
  (measured in the rig run and reported).

## Acceptance criteria

- [x] AC1 Session header with version, commit hash and all MCM values at every campaign start (unit test for
  the formatter, rig: health check reads it from this process).
- [x] AC2 One-click run and window run each log RUN, per-action SMELT/REFINE with stamina before->after, and
  RUN-END with material before->after (rig: auto-run and overview scenarios check the lines against the
  executed preview).
- [x] AC3 Every overview and advisor button click a scenario performs appears as a `UI`/`ADVISOR` line with the
  button id and result (rig).
- [x] AC4 `DAY` line after a daily tick with travel recovery folded in; no hourly travel lines (rig:
  travel-stamina scenario).
- [x] AC5 Proof log default on; switching it off leaves only header + errors (unit test on the gate);
  no personal data (unit test: no line contains `Environment.UserName` or a drive path).
- [x] AC6 SM suite green, unit tests green, log size of the suite run reported.

Evidence: rig job 20261216-010048-83d3 (commit 9115af8 = this slice plus the advisor polish), 10/10 scenarios,
429 checks passed, 0 failed, 20 screenshots. Checks: log.session-start-line, log.config-line (AC1);
auto.proof-run-line/-actions/-run-end-counts/-run-end-mats, proof.window-run (AC2); proof.ui-lines,
proof.advisor-click-lines, auto.proof-ui-line (AC3); proof.day-line, proof.no-hourly-travel-line (AC4);
log.proof-gate-off plus ProofLogFormatTests (AC5). Unit tests 327 green. The whole suite run wrote
smithingsuite.log of 10,258 bytes (109 lines, five game processes) (AC6).

## Out of scope

Log viewer, uploading logs, changing what the features do.
