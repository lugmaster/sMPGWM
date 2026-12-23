# sMPGWM handoff — remaining combat issues

Start from `factions_update` at `bfbcec34` or later. The [nine-item refactor](factions-update-52037b0a-refactors.md) is complete. Read [AGENTS.md](../AGENTS.md) before editing. Preserve Tier 1 data, host authority, protocol 46, 60 Hz simulation and 30 Hz networking. Keep each fix and its regression tests in a separate commit. Flag any proposed change to delivery guarantees or audio priority for review.

## 1. Reduce the first combat frame spike

**Start here.** The cold frame took 16.91–25.74 ms against a 16.67 ms target. In the instrumented VSync-on run, first-volley submission and host encoding together took 13.77 ms. Main-thread JIT compilation accounted for 11.89 ms across 306 methods. GPU p95 was 0.24 ms and no canvas pipelines compiled during combat.

1. Run the [combat profile](../sMPGWM.Tests/CombatPresentationProfile.cs) in fresh processes. Record at least five runs per variant on the same machine. Compare Debug with Release and check which paths are actually cold in a normal host session. The fixture performs its first network encode during combat.
2. Measure the effect of preparing the most expensive CPU paths during loading. Start at [GameSessionFactory](../sMPGWM.Game/Scripts/GamePlaySystem/GameSessionFactory.cs#L237) and [PresentationWarmup](../sMPGWM.Game/Scripts/VfxSystem/PresentationWarmup.cs). Keep live gameplay, audio, event sequences and published baselines untouched.
3. Report first-frame median and worst time, JIT time, added loading time, subsequent frame p95 and host encoding p95. The previous VSync-on p95 values were 17.99 ms and 0.122 ms respectively. Keep the change only if cold frames improve consistently without new recurring allocations or steady-state regressions.

## 2. Diagnose the intermittent ENet shot timeout

`RemoteThrustersShieldImpactAndHud` missed the live shot once while the shield ripple, HUD and other cues arrived. It passed in isolation and on the full rerun. The cause remains open.

In [PresentationTransportScenario](../sMPGWM.Tests/NetworkSystem/PresentationTransportScenario.cs), observe `ShotPresentationCleared` **before** signalling client readiness. Capture the initial and final `WeaponBaselineCutoff`, `ShotDedupHighWater`, `PendingShotHighWater` and host `ShotBytesPublished`. These counters cover the whole session. If the failure recurs, trace item 123 through [receive, admission, expiry and reset](../sMPGWM.Game/Scripts/NetworkSystem/NetworkManager.Weapons.cs#L118) to distinguish the causes.

Preserve exactly one live presentation despite duplicate packets, suppression of the deliberately discarded item 124 and reliable shield recovery. Keep existing assertions and timeouts. Report the failure rate over repeated runs and rerun all ENet scenarios after any fix.

## 3. Compare remote combat audio under saturation

Both 24-voice pools started all 225 local requests each. They dropped 1,642 weapon and 1,214 impact cues. [PositionalSoundPool](../sMPGWM.Game/Scripts/VfxSystem/PositionalSoundPool.cs#L63) combines matching remote cues at 400 pixels or farther. Four remote ships in the fixture are closer.

Compare the current mix with grouping identical nearby remote cues from the same origin and tick. Keep pool sizes, gain, routing and the 15-tick local priority window fixed. Check local starts, distinct remote sources heard, preemptions and directional clarity. WASAPI passed at 48 kHz, but perceived balance still needs a listening comparison. Add coverage in [CombatPresentationTests](../sMPGWM.Tests/CombatPresentationTests.cs) before adopting a policy change.

## Reproduce from the repository root

Use Godot 4.7.2 .NET with imported assets. Run the profile separately from other tests.

```powershell
dotnet test sMPGWM.Tests -p:RunSettingsFilePath= --filter 'FullyQualifiedName~GodotIntegrationTests.CombatProfile' --logger 'console;verbosity=normal'
dotnet test sMPGWM.Tests -p:RunSettingsFilePath= --filter 'FullyQualifiedName~RemoteThrustersShieldImpactAndHud'
dotnet test sMPGWM.Tests -p:RunSettingsFilePath= --filter 'FullyQualifiedName~StationTransportTests'
dotnet test sMPGWM.Tests
```

Add `-c Release` for the Release comparison. See the [test guide](../sMPGWM.Tests/README.md#optional-integrations) for separate VSync and audible WASAPI runs. The last baseline was 1,176 default entries and 14 explicit checks passing. The ten-ship profile simulates one rendering process. End-to-end 30 Hz delivery with ten real peers remains unverified.
