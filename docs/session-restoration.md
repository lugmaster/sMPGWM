# Session restoration

The host captures a completed, idle physics step. A new host session installs that state in a fresh world and resumes at the next step. The snapshot is currently in memory. Saving sessions to disk and reconnecting remote players remain future work.

## What survives

| State | Behaviour on restore |
| --- | --- |
| World clock | Resume from `CompletedTick`. Cooldowns and active reloads keep their original deadlines in simulation ticks. Time outside the session does not advance them. |
| Ship movement | Keep position, rotation, velocity, movement configuration and revisions. Keep the automatic braking preference. |
| Cargo and equipment | Keep item identities, locations, counts, standalone ingredient qualities, weapon fire groups, equipped consumable types and committed upgrades. Each installed ingredient retains its definition, quality and ordered modifier choices. |
| Derived attributes | Resolve the base item and tier from the prepared game data. Validate the installed choices and recalculate effective attributes and the execution plan. |
| Item runtime | Keep rounds, revision, accepted action sequence, last accepted tick and the exact next eligible tick, including its fractional part. A valid equipped reload resumes with its saved start and deadline. |
| High-tech abilities | Preserve cloak drain, the damage samples still inside its rolling window, and the cooldown due on exit. Shield blocking keeps its original deadline and reduction. |
| Hotbar and lasers | Restore the saved local layout across both rows, including disabled consumable shortcuts. The host checks restored beam toggles against the current shortcuts and control state before firing. |
| Projectiles | Resume active flights from the completed tick with their original launch time, travel limit, faction and outgoing damage. Rebuild visuals without replaying launch effects. |

## What starts fresh

| State | Behaviour on restore |
| --- | --- |
| Held controls | Clear direction, aim angle, aim flag, afterburner and brake requests, fire mask and the equipment revision attached to the input. New input drives the next step. The equipment's own revision survives. |
| Continuous fire | Clear the previous held-input history (`_lastEligibleTick`) and the timing correction from a completed reload (`_completedReloadDuration`). Only input received after restore can establish continuous fire. |
| Requests and menus | Discard queued commands and pending replies. Close the upgrade preview and discard staged choices. Unspent ingredients stay in cargo. A committed upgrade stays installed and its ingredients stay consumed. |
| Presentation | Clear applied and displayed movement flags, interpolation offsets, animation progress and queued audiovisual effects. Render the restored ship at its current transform without replaying old events. |
| Transport | Start a new session with a new identity and empty input history. The current startup path accepts only the host's participant binding. |

### Example at 60 physics steps per second

At 24 actions per second, an action accepted at tick 0 sets the next deadline to 2.5. Restoring after tick 2 keeps that deadline. A fresh press at tick 3 is accepted and schedules the following action at 5.5. Uninterrupted input would have scheduled it at 5. Loading cannot bypass the cooldown or generate catch-up actions.

## Live multiplayer

These rules apply when creating a session from `RestoredWorldState`. Live movement updates use `MovementSample` and continue to carry the sampled input and applied flags. Joining, reconciliation and recovery keep their existing synchronization rules.

## Regression coverage

- [World restoration](../sMPGWM.Tests/WorldSystem/RestoredWorldTests.cs) checks neutral controls before publication and a subsequent live movement update.
- [Host restart](../sMPGWM.Tests/GamePlaySystem/RestoredSessionTests.cs) checks the clock, held controls, queued reload requests and spent rounds.
- [Equipment restoration](../sMPGWM.Tests/WorldSystem/WeaponReloadRestorationTests.cs) checks upgrade reconstruction, fractional deadlines, continuous input and active versus completed reloads.
- [Armory previews](../sMPGWM.Tests/UiSystem/StationUpgradingMenuTests.cs) checks cargo before and after applying upgrades.
