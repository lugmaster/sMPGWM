using System.Diagnostics;
using System.Runtime;
using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

internal static class CombatPresentationProfile
{
    internal static bool UseWasapi => System.Environment.GetEnvironmentVariable("SMPGWM_COMBAT_WASAPI") == "1";

    internal static async Task<int> Run(string reportPath)
    {
        const int players = 10, stations = 4, frames = 300, shotsPerVolley = players * 3;
        var tree = (SceneTree)Engine.GetMainLoop();
        using var context = new TestWorldContext();
        var world = context.GameWorld;
        TestWorldContext.InstallPirateStations(world, stations);
        var center = world.SpaceStations[0].Position + Vector2.Right * 600;
        var camera = new Camera2D { Position = center };
        world.AddChild(camera);
        camera.MakeCurrent();
        var session = Guid.NewGuid();
        var assets = VfxAssetProvider.Current;
        var profile = GameplayDefinitions.Current.WeaponPresentations.GetById("smg_standard").Index;
        var owners = new PlayerSession[players];
        var indices = new Dictionary<string, int>(players);
        Func<string, int> index = id => indices[id];
        var publishers = new GameplayDeltaState[players];
        var capture = new ShipGameplaySyncState();
        var samples = new MovementSample[players];
        var movement = new byte[MovementWire.SnapshotHeaderBytes + players * MovementWire.SampleBytes];
        var volley = new AcceptedShot[shotsPerVolley];
        var shotBytes = new byte[ShotEventCodec.HeaderBytes + ShotEventCodec.MaxEvents * ShotEventCodec.EventBytes];
        var volleyTimes = new double[frames / 4];
        var aimTimes = new double[frames];
        var networkTimes = new double[frames / SimulationTiming.StepsPerNetworkTick];
        var effects = new ShotPresentationController();
        var tools = new ToolPresentationController();
        var consumables = new ConsumablePresentationController();
        var orbs = new DisruptiveExplosionPresentation();
        var explosions = new ExplosionPresentationController();
        world.AddChild(effects);
        world.AddChild(tools);
        world.AddChild(consumables);
        world.AddChild(orbs);
        world.AddChild(explosions);
        var memory = Performance.GetMonitor(Performance.Monitor.MemoryStatic);
        var managed = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        effects.Initialize(assets);
        explosions.Initialize();
        tools.Initialize(assets);
        consumables.Initialize(assets);
        orbs.Initialize(assets);
        effects.Clear(0, session);
        tools.Clear(0, session);
        consumables.Clear(0, session);
        var prepareMs = Elapsed(start);
        managed = GC.GetAllocatedBytesForCurrentThread() - managed;
        memory = Performance.GetMonitor(Performance.Monitor.MemoryStatic) - memory;

        var engineStartMs = 0d;
        try
        {
            for (var i = 0; i < players; i++)
            {
                var id = Guid.NewGuid().ToString("N");
                indices.Add(id, i + 1);
                var offset = Vector2.FromAngle(Mathf.Tau * i / players) * 280;
                world.Spawn(new ShipSpawnRecord(i + 1, id, "fighter", center + offset, (-offset).Angle(), Vector2.Zero));
                var owner = owners[i] = world.Players[i + 1];
                var ship = owner.ControlledShip!;
                var startEngine = Stopwatch.GetTimestamp();
                ship.ShipPresentation.Engine.Update(FlightState.FlyingMaxSpeed, ShipManeuver.Forward, .3, i == 0);
                if (i == 0) engineStartMs = Elapsed(startEngine);
                publishers[i] = new GameplayDeltaState();
                for (var j = 0; j < 3; j++)
                {
                    var item = i * 3 + j;
                    volley[item] = new(session, 0, (ulong)(item + 1), i + 1, owner.ControlGeneration,
                        1, profile, j, ship.Position, center - offset, Vector2.Right, true, true);
                }
            }

            Assert.That(world.StationPool!.ActiveCount, Is.EqualTo(stations));
            var listener = new AudioListener2D();
            owners[0].ControlledShip!.AddChild(listener);
            listener.MakeCurrent();
            var readyHost = System.Environment.GetEnvironmentVariable("SMPGWM_COMBAT_READY_HOST") == "1";
            var prepareCombat = System.Environment.GetEnvironmentVariable("SMPGWM_COMBAT_SKIP_PREPARE") != "1";
            var firstRevision = owners[0].ControlledShip!.GameplaySyncRevision;
            var cpuStart = Stopwatch.GetTimestamp();
            if (prepareCombat) PresentationWarmup.PrepareCombat(host: true);
            var cpuMs = Elapsed(cpuStart);
            Assert.That(owners[0].ControlledShip!.GameplaySyncRevision, Is.EqualTo(firstRevision));
            Assert.That(publishers[0].PublishedRevision, Is.Zero);
            Assert.That(effects.PendingCount + effects.ActiveEffects + tools.ActiveCount, Is.Zero);
            Assert.That(effects.ShotAudioMetrics.HighWater + effects.ImpactAudioMetrics.HighWater, Is.Zero);
            Assert.That(consumables.HasActiveEffects, Is.False);
            var warmupStart = Stopwatch.GetTimestamp();
            var warmup = PresentationWarmup.Start(world, owners[0].ControlledShip!.ShipPresentation);
            if (readyHost)
            {
                world.StationPool.AimTurrets(world);
                effects.Advance(0, 0);
                tools.Advance(0, 0);
                EncodeWorld(0);
            }
            await tree.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var warmupMs = Elapsed(warmupStart);
            using (var image = warmup.GetTexture().GetImage())
                Assert.That(image.GetUsedRect().HasArea(), Is.True, "The loading viewport must draw the samples.");
            warmup.QueueFree();
            await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var contact = new Vector2(32, 0);
            var kit = GameplayDefinitions.Current.Items.GetIndexById("weapon_kit");
            var driver = AudioServer.GetDriverName();
            if (UseWasapi) Assert.That(driver, Is.EqualTo("WASAPI").IgnoreCase, "The requested audio driver did not start.");
            var master = AudioServer.GetBusIndex("Master");
            var weapons = AudioServer.GetBusIndex(AudioSettings.WeaponsBus);
            var hits = AudioServer.GetBusIndex(AudioSettings.ImpactsBus);
            var masterPeak = -200f;
            var weaponsPeak = -200f;
            var impactPeak = -200f;
            var firstKitsMs = 0d;
            var firstEnqueueMs = 0d;
            var firstAdvanceMs = 0d;
            using var audio = CombatAudioProbe.Create(effects, players);
            using var probe = new CombatFrameProbe(tree.Root, frames);
            var firstMix = MixTime();
            var compiled = JitInfo.GetCompiledMethodCount(currentThread: true);
            var jitTime = JitInfo.GetCompilationTime(currentThread: true);
            var volleyJit = TimeSpan.Zero;
            var encodeJit = TimeSpan.Zero;
            var steadyBytes = 0L;
            for (var frame = 0; frame < frames; frame++)
            {
                var beforeSubmission = GC.GetAllocatedBytesForCurrentThread();
                var startFrame = Stopwatch.GetTimestamp();
                var tick = frame + SimulationTiming.StepsPerNetworkTick;
                if (frame == 0)
                    for (var i = 0; i < players; i++)
                    {
                        var ship = owners[i].ControlledShip!;
                        consumables.Enqueue(new(session, tick, i + 1, i + 1, i + 1, kit, ship.Position), ship, ship, i == 0);
                    }
                consumables.Advance(tick, tick, owners[0].ControlledShip!.ShipRuntime);
                var aim = Stopwatch.GetTimestamp();
                if (frame == 0) firstKitsMs = Stopwatch.GetElapsedTime(startFrame, aim).TotalMilliseconds;
                world.StationPool.AimTurrets(world);
                aimTimes[frame] = Elapsed(aim);
                var enqueue = Stopwatch.GetTimestamp();
                var firing = frame % 4 == 0;
                if (firing)
                {
                    var pulse = new AcceptedToolPulse(session, tick, 1, 1, tick, ToolKind.Mining, 0, 4,
                        owners[0].ControlledShip!.Position, center, center + Vector2.Up * 10);
                    tools.Enqueue(pulse, true);
                    for (var i = 0; i < volley.Length; i++)
                    {
                        var targetIndex = (i / 3 + players / 2) % players;
                        var target = owners[targetIndex].ControlledShip!;
                        var previousRevision = target.ShipRuntime.Revision;
                        target.ShipRuntime.ResolveDamage(.01);
                        var hit = target.RecordShieldImpact(targetIndex + 1, contact, previousRevision);
                        target.ShipPresentation.PresentShieldContact(new(hit.Revision, hit.LocalPoint));
                        volley[i] = volley[i] with { Tick = tick, Sequence = frame / 4 + 1, ShieldImpact = hit,
                            Endpoint = target.ToGlobal(contact) };
                        effects.Enqueue(volley[i], owners[i / 3].ControlledShip, local: i / 3 == 0);
                    }
                }
                var advance = Stopwatch.GetTimestamp();
                effects.Advance(tick);
                tools.Advance(tick, tick);
                if (firing) volleyTimes[frame / 4] = Elapsed(startFrame);
                if (frame == 0)
                {
                    firstEnqueueMs = Stopwatch.GetElapsedTime(enqueue, advance).TotalMilliseconds;
                    firstAdvanceMs = Elapsed(advance);
                    volleyJit = JitInfo.GetCompilationTime(currentThread: true) - jitTime;
                }
                if (frame % SimulationTiming.StepsPerNetworkTick == 0)
                {
                    var encode = Stopwatch.GetTimestamp();
                    EncodeWorld(tick);
                    if (firing)
                        for (var i = 0; i < volley.Length; i += ShotEventCodec.MaxEvents)
                        {
                            var count = Math.Min(ShotEventCodec.MaxEvents, volley.Length - i);
                            ShotEventCodec.EncodeInto(volley.AsSpan(i, count),
                                shotBytes.AsSpan(0, ShotEventCodec.HeaderBytes + count * ShotEventCodec.EventBytes),
                                assets.WeaponProfileCount);
                        }
                    networkTimes[frame / SimulationTiming.StepsPerNetworkTick] = Elapsed(encode);
                }
                var submitted = Stopwatch.GetTimestamp();
                if (frame >= frames / 2) steadyBytes += GC.GetAllocatedBytesForCurrentThread() - beforeSubmission;
                if (frame == 0)
                {
                    encodeJit = JitInfo.GetCompilationTime(currentThread: true) - jitTime - volleyJit;
                    compiled = JitInfo.GetCompiledMethodCount(currentThread: true) - compiled;
                }
                await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                probe.Record(frame, startFrame, submitted, Stopwatch.GetTimestamp());
                if (firing) audio?.Record(volley);
                masterPeak = Peak(master, masterPeak);
                weaponsPeak = Peak(weapons, weaponsPeak);
                impactPeak = Peak(hits, impactPeak);
            }

            var mixProgress = MixTime() - firstMix;
            if (UseWasapi)
            {
                Assert.That(AudioServer.GetDriverName(), Is.EqualTo("WASAPI").IgnoreCase);
                Assert.That(mixProgress, Is.GreaterThan(1d), "The output mix clock must advance.");
                Assert.That(masterPeak, Is.GreaterThan(-80f));
                Assert.That(weaponsPeak, Is.GreaterThan(-80f));
                Assert.That(impactPeak, Is.GreaterThan(-80f));
            }
            var muzzle = effects.MuzzleMetrics(profile);
            var tracer = effects.TracerMetrics(profile);
            var impact = effects.ImpactMetrics(profile);
            Assert.That(effects.QueueDrops + muzzle.Dropped + tracer.Dropped + impact.Dropped + effects.ShieldMetrics.Dropped, Is.Zero);
            Assert.That(impact.HighWater, Is.GreaterThanOrEqualTo(shotsPerVolley));
            var shots = effects.ShotAudioMetrics;
            var impacts = effects.ImpactAudioMetrics;
            Assert.That(shots.HighWater, Is.EqualTo(shots.Capacity));
            Assert.That(impacts.HighWater, Is.EqualTo(impacts.Capacity));
            Assert.That(shots.Preempted + impacts.Preempted, Is.Positive);
            Assert.That(shots.LocalStarted, Is.EqualTo(frames / 4 * 3));
            Assert.That(impacts.LocalStarted, Is.EqualTo(shots.LocalStarted));
            Assert.That(tools.Metrics(0).HighWater, Is.Positive);
            Assert.That(consumables.KitMetrics.HighWater, Is.EqualTo(players));
            Assert.That(consumables.KitMetrics.Active, Is.Zero);
            var measurements = $"Combat profile {RenderingServer.GetVideoAdapterName()} {RenderingServer.GetCurrentRenderingDriverName()}, " +
                $"VSync {DisplayServer.WindowGetVsyncMode()}, {players} ships, {stations} stations, {frames} frames\n" +
                $"Pool setup {assets.PoolNodeCount} nodes in {prepareMs:F2} ms, Godot static delta {memory / 1048576:F2} MiB, " +
                $"managed allocations {managed / 1048576d:F2} MiB, first engine start {engineStartMs:F3} ms\n" +
                $"CPU preparation {cpuMs:F3} ms, enabled {prepareCombat}, ready host {readyHost}, submission allocations in last {frames / 2} frames {steadyBytes} bytes\n" +
                $"Loading draw {warmupMs:F3} ms, volley CPU submission {FirstAndLater(volleyTimes)}\n" +
                $"First submission breakdown in ms, kits {firstKitsMs:F3}, aim {aimTimes[0]:F3}, tool pulse and hit processing {firstEnqueueMs:F3}, " +
                $"effects and audio advance {firstAdvanceMs:F3}\n" +
                $"First submission thread JIT {compiled} methods, volley {volleyJit.TotalMilliseconds:F3} ms, encoding {encodeJit.TotalMilliseconds:F3} ms\n" +
                $"Subsequent turret aim {Stats(aimTimes)}, host snapshot and event encoding {FirstAndLater(networkTimes)}\n" +
                $"First submission start to post-draw {probe.FrameIntervals[0]:F3} ms, subsequent post-draw intervals {Stats(probe.FrameIntervals)}\n" +
                $"End of CPU submission to pre-draw {FirstAndLater(probe.BeforeDraw)}, pre-draw to post-draw {FirstAndLater(probe.Draw)}, " +
                $"post-draw to next process including pacing and physics {FirstAndLater(probe.AfterDraw)}\n" +
                $"Render setup CPU {FirstAndLater(probe.Setup)}, {ViewportTimings(probe)}\n" +
                $"{probe.CanvasSummary()}\n" +
                $"Peak muzzle/tracer/impact/shield/kits {muzzle.HighWater}/{tracer.HighWater}/{impact.HighWater}/{effects.ShieldMetrics.HighWater}/{consumables.KitMetrics.HighWater}\n" +
                $"Audio {driver}, output {AudioServer.OutputDevice}, {AudioServer.GetMixRate()} Hz, reported latency {AudioServer.GetOutputLatency() * 1000:F1} ms, " +
                $"mix clock advanced {mixProgress:F3} s, peak Master/Weapons/Impacts {masterPeak:F1}/{weaponsPeak:F1}/{impactPeak:F1} dB\n" +
                $"Weapons {VoiceSummary(shots, frames / 4 * shotsPerVolley)}\nImpacts {VoiceSummary(impacts, frames / 4 * shotsPerVolley)}" +
                audio?.Finish();
            File.WriteAllText(reportPath, new XElement("test-run", new XAttribute("passed", 1),
                new XElement("measurements", measurements)).ToString());
            return 0;
        }
        finally
        {
            foreach (var publisher in publishers) publisher?.Dispose();
        }

        void EncodeWorld(long tick)
        {
            for (var i = 0; i < players; i++)
            {
                var owner = owners[i];
                samples[i] = MovementStateAdapter.Capture(i + 1, owner, tick);
                var ship = owner.ControlledShip!;
                if (publishers[i].PublishedRevision == ship.GameplaySyncRevision) continue;
                ship.CaptureGameplaySyncState(capture);
                publishers[i].Encode(i + 1, capture);
            }
            MovementWire.SnapshotInto(session, tick, samples, index, movement);
        }
    }

    private static double Elapsed(long start) => Stopwatch.GetElapsedTime(start).TotalMilliseconds;

    private static double MixTime() => Time.GetTicksUsec() / 1_000_000d - AudioServer.GetTimeSinceLastMix();

    private static float Peak(int bus, float previous) => Math.Max(previous, Math.Max(
        AudioServer.GetBusPeakVolumeLeftDb(bus, 0), AudioServer.GetBusPeakVolumeRightDb(bus, 0)));

    private static string VoiceSummary(SoundPoolMetrics pool, int requests)
    {
        var remote = requests - pool.LocalStarted;
        var started = remote - pool.Dropped - pool.Combined - pool.Culled;
        return $"peak {pool.HighWater}/{pool.Capacity}, local starts {pool.LocalStarted}, inferred remote starts {started}/{remote}, " +
            $"dropped {pool.Dropped}, combined {pool.Combined}, culled {pool.Culled}, preempted {pool.Preempted}";
    }

    private static string ViewportTimings(CombatFrameProbe probe)
    {
        var offset = probe.FirstMeasurement;
        if (offset < 0 || offset >= probe.Cpu.Length - 1) return "viewport timestamps unavailable";
        var gpu = probe.Gpu[offset] > 0 ? FirstAndLater(probe.Gpu[offset..]) : "unavailable";
        return $"viewport timestamps ({probe.Cpu.Length - offset} samples, first available after {offset + 1} draws), " +
            $"CPU {FirstAndLater(probe.Cpu[offset..])}, GPU {gpu}";
    }

    private static string FirstAndLater(double[] samples) => $"first {samples[0]:F3} ms, subsequent {Stats(samples)}";

    private static string Stats(double[] samples)
    {
        Array.Sort(samples, 1, samples.Length - 1);
        return $"p50 {samples[samples.Length / 2]:F3} ms, p95 {samples[samples.Length * 95 / 100]:F3} ms";
    }
}
