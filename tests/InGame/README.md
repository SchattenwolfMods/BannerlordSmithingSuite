# In-game test scenarios

`SmithingSuite.Scenarios` is a plugin module for the Bannerlord test rig (the sibling
`BannerlordTestRig` repo). It holds `IScenario` implementations that the rig's harness
(`TestRig.Harness`) discovers and runs inside a real campaign.

It exists for the test rig only. It is not part of the shipped mod, not in the normal mod build
and not in any solution; never install it for normal play.

## Build

The rig runner builds it, not you. It builds `src/SmithingSuite.csproj`, then the harness, then
`SmithingSuite.Scenarios/SmithingSuite.Scenarios.csproj`, all with the same
`/p:BannerlordModulesPath=<stage folder>`. This project references the staged `SmithingSuite.dll`
and `TestRig.Harness.dll` from that folder and copies its own DLL, PDB and `SubModule.xml` to
`<stage folder>\SmithingSuite.Scenarios\`.

## Scenarios

| Id | Class | Checks |
|----|-------|--------|
| `smithing.smelt-then-refine` (SM-1) | `SmeltThenRefineScenario` | every weapon and material already in the roster is stashed, `MaxSmeltValue` pinned to 0, the weapon stack checked unlocked, and 12 weapons so that smelting all of them would exceed the smelt share (checked); one run smelts and refines, removes exactly the smelted weapons, keeps the first SMELT phase (its charcoal refines included) within the stamina share, measured at the start of the REFINE phase, and executes at least one refine inside the REFINE phase itself (charcoal refines of the smelt phases do not count); every restore step runs on its own |
| `smithing.nothing-to-do` (SM-2) | `NothingToDoScenario` | with no crafted weapons and no crafting materials but full stamina, one run reports `NothingHappened` with no entries and leaves item counts, every smith's stamina and the main hero's gold unchanged; setup checks the connector sees every smith and removes those items for good |
| `smithing.charcoal-limit` (SM-4) | `CharcoalLimitScenario` | only the main hero has stamina (max, checked to cover every possible refine and smelt), share 50 %, every weapon and material stashed; the weapon is the first ordinary one whose vanilla smelt output costs 1 charcoal and yields no wood. (a) no wood, no charcoal: nothing smelted or refined, weapons and charcoal unchanged. (b) no charcoal, 4 wood, weapons = vanilla charcoal ceiling + 2: the first executed action is a wood -> charcoal refine with the hero's vanilla yield, no planned smelt is refused, every smelt starts with charcoal >= 1 and takes exactly 1, smelted = charcoal made - charcoal used by iron refines, wood and charcoal are used up; every restore step runs on its own |
| `smithing.smelt-guards` (SM-5) | `SmeltGuardsScenario` | a locked stack, a player-made weapon, a `Fine` stack of the ordinary item (added first) and a stack at the value limit set on the MCM instance each get the expected block reason from the connector, `ExecuteSmelt` refuses the locked, player-made and `Fine` stacks with full stamina and charcoal in stock, and all four survive a run that smelts the ordinary stack; the player-made flag is set with vanilla `ItemObject.InitAsPlayerCraftedItem` on an existing item and reset in the same tick; roster, locks, flag, stamina and MCM values are restored afterwards, each restore step on its own |
| `smithing.overview-window` (SM-6a) | `OverviewWindowScenario` | opens the Smithy overview the way the town option does and checks the live Gauntlet tree: screen on top, all section/list/button widget ids present, 9 material rows, at least one smith row, Execute enabled for a non-empty plan; closing removes the screen and leaves roster and stamina unchanged; with no smithing inputs the plan is empty and Execute is disabled. Proves structure, not looks (screenshot pending) |
| `smithing.overview-stale` (SM-6b) | `OverviewStaleScenario` | a preview executes nothing; adding one weapon after the preview makes `Execute(preview)` return `Stale` with no action and an unchanged state (AC13); a fresh preview executes exactly the planned sequence and leaves the live material stock equal to the preview's after-state (AC12) |
| `smithing.travel-stamina` (SM-3) | `TravelStaminaScenario` | outside any settlement, with stamina 0 and multiplier 0.6 set on the MCM instance only (the mod's hourly tick must bridge it), each party hero gains exactly `hours x Round(vanilla hourly rate x 0.6)` over `Days(1)`; setup checks the max stamina leaves room for 24 hours of gain and `hours.max` checks that at most 24 hours passed, so the clamp cannot mask a wrong gain; MCM values and stamina are restored afterwards |
