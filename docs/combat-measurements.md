# First combat frame and remote cues

## What is cold on the host

[Session startup](../sMPGWM.Game/Scripts/GamePlaySystem/GameSessionFactory.cs) activates synchronization before the loading draw. On each network tick the [host](../sMPGWM.Game/Scripts/NetworkSystem/SynchronizationCoordinator.cs) captures movement, even in a solo session. With a ready peer it also [encodes gameplay changes](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.GameplayDeltas.cs), including the initial ship revision. Idle rendering aims station turrets and advances weapon and tool presentation. None of these steps needs a shot.

The [shot encoder](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.Weapons.cs) needs both a ready peer and a staged event. A first hit can also take a new shield contact branch in [gameplay replication](../sMPGWM.Game/Scripts/NetworkSystem/GameplayDeltaState.cs). Kit activation, damage, beam setup, visual playback and positional audio can still be cold.

## Timing method

Run the [combat profile](../sMPGWM.Tests/README.md#optional-integrations) by itself. Each run starts a fresh Godot 4.7.2 .NET process with D3D12 Forward+, a GeForce RTX 4060 Ti, VSync and dummy audio. The fixture renders 300 frames with ten simulated ships and four stations. It submits 30 shots every four steps and encodes on every second step. It measures one rendering process and excludes RPC delivery, actual peer simulation and end-to-end latency.

The cold fixture first encodes movement, gameplay and shots during combat. The ready-host variant also runs an idle render update and encodes movement and gameplay at tick zero using the fixture's publishers. Both variants leave the first shot and first shield contact for the measured frame. The first interval begins at submission and ends at post-draw. Subsequent intervals include display pacing. JIT time is the submitting thread's compilation time within the first volley and encode. Loading cost measures the preparation call separately from the loading draw. Allocation counts cover synchronous submission and encoding on that thread over the final 150 frames.

## Results on 23 December 2026

The original fixture at `bfbcec34` took 24.168 ms median and 25.261 ms worst in Debug, and 22.879 ms median and 26.185 ms worst in Release, over five runs each. Use the paired results below to assess preparation. They use the same instrumented build per configuration, alternate run order and include five fresh processes per row. All times are milliseconds. Each p95 column reports the median of the five per-run p95 values.

| Build | Fixture | Prepare | First median | First worst | JIT median | Added loading median | Later frame p95 | Host encode p95 |
|---|---|---|---:|---:|---:|---:|---:|---:|
| Debug | Cold | Off | 18.269 | 19.110 | 12.451 | 0 | 18.753 | 0.109 |
| Debug | Cold | On | 14.416 | 19.222 | 8.093 | 4.605 | 17.138 | 0.110 |
| Debug | Ready | Off | 13.412 | 18.231 | 8.078 | 0 | 18.424 | 0.103 |
| Debug | Ready | On | 9.490 | 12.709 | 4.208 | 4.589 | 18.103 | 0.105 |
| Release | Cold | Off | 16.230 | 17.850 | 10.746 | 0 | 17.520 | 0.090 |
| Release | Cold | On | 13.141 | 15.830 | 7.419 | 4.005 | 17.914 | 0.089 |
| Release | Ready | Off | 12.004 | 15.813 | 6.817 | 0 | 17.406 | 0.091 |
| Release | Ready | On | 9.100 | 9.834 | 3.698 | 4.064 | 17.102 | 0.086 |

Keep the loading step. It improved the first interval in all ten ready-host pairs and eight of ten cold pairs. On ready hosts it reduced first-submission JIT counts from 191 to 137 methods in Debug and from 177 to 129 in Release. The host encodes one private example into stack memory during loading. Other methods are prepared without invoking gameplay or audio callbacks. The existing GPU warmup still draws once.

All 40 runs allocated zero managed bytes in the measured steady-state work. Later frame p95 fell in three comparisons. Cold Release rose by 0.394 ms, within the observed 17.180–19.088 ms control range. Host encode p95 moved by at most 0.005 ms. There was no consistent steady-state slowdown. The 16.67 ms budget remains a target. Two prepared cold Debug runs exceeded it and the worst rose by 0.112 ms. VSync-on frame p95 also remains above budget.

## ENet shot timeout

The isolated `RemoteThrustersShieldImpactAndHud` scenario had **0 failures in 10 runs**. Every host went from 0 to 309 published shot bytes, matching three 103-byte packets. Every client went from 0 to 1 for both `ShotDedupHighWater` and `PendingShotHighWater`. The client baseline cutoff ranged from 355 to 440 at readiness and from 423 to 507 at the end. Two clients cleared presentation twice before readiness. None cleared it between readiness and the live shot. Every client presented item 123 once, suppressed item 124, observed two further clears during forced recovery and recovered the second ripple through reliable state.

Run the [transport test](../sMPGWM.Tests/NetworkSystem/StationTransportTests.cs) with `--logger 'console;verbosity=normal'` to see both peers' traces. These counters span the entire session. A high-water mark cannot identify an individual shot. If the timeout recurs, trace item 123 through [packet decode, sequence admission, pending expiry and reset](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.Weapons.cs). The prior miss remains unexplained. Delivery guarantees, assertions and timeouts are unchanged.

## Nearby remote sounds under load

Two separate Debug WASAPI passes at 48 kHz used the same fixture, 24 voices per pool and a 15-tick local priority window. Both used the default output with 10 ms reported latency. Only the test can extend the existing grouping rule inside 400 pixels. Grouping requires the same remote playback tick, position, sound, bus and gain. Local voices always remain separate.

| Pool | Grouping | Local starts | Remote starts | Remote origins after draw | Combined | Dropped | Preempted |
|---|---|---:|---:|---:|---:|---:|---:|
| Weapons | Current | 225 | 373 | 149 | 10 | 1,642 | 178 |
| Weapons | Include nearby | 225 | 295 | 287 | 590 | 1,140 | 156 |
| Impacts | Current | 225 | 517 | 152 | 294 | 1,214 | 297 |
| Impacts | Include nearby | 225 | 482 | 261 | 964 | 579 | 283 |

Each pool received 225 local and 2,025 remote requests. Remote starts are inferred from the request counters. Each of the nine remote shooters contributes at most one distinct origin per pool per volley, or 675 opportunities across 75 volleys. The probe counts voices from that volley still playing immediately after drawing. A voice can be interrupted later. The grouped mix retained more origins and interrupted fewer voices, though five remote launch origins still survived only two volleys each.

The tests verify separate left and right sources, panning, routing, gain, tick boundaries and local priority. The two Master recordings had stereo RMS levels of −17.73 and −17.72 dBFS, respectively, and no full-scale samples. The right channel was louder by 1.91 and 1.92 dB. These whole-mix levels cannot establish whether a player can distinguish individual bearings.

**Review pending.** Keep the current mix in game. Listen to both [profile captures](../sMPGWM.Tests/README.md#optional-integrations) at the same volume before deciding whether the extra remote coverage helps directional clarity or masks local fire.

## Integration checks

All 1,176 default entries passed. The designer export, rendered host repair, combat profile and final 11-scenario ENet run also passed. The shot scenario passed in all three ENet suite runs in addition to the ten isolated runs above.

During validation the [wallet restoration test](../sMPGWM.Tests/NetworkSystem/LanAccountRestorationScenario.cs) exposed a separate race. The host could exit immediately after confirming the payment. A returning client logged a host disconnect during teardown and crashed in native Godot code. The test now keeps the host alive until the returning client disconnects, as for the other clients. Three isolated reruns and the final suite passed with this change. The native crash site remains unknown. No game disconnect handling changed.
