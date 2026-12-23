using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class SystemSoundTests
{
    [Test]
    public void DroneVoicesFollowNearbySwarmsAndStopOnDepartureOrReset()
    {
        var viewport = new SubViewport { Size = new(800, 600), AudioListenerEnable2D = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(viewport);
        try
        {
            var listener = new AudioListener2D { Position = new(3200, 3600) };
            viewport.AddChild(listener);
            listener.MakeCurrent();
            var sound = VfxAssetProvider.Current.GetSound(GameplayDefinitions.Current.SoundEffects.Drones);
            var pool = new DroneSoundPool(viewport, sound);
            var voice = viewport.GetNode<AudioStreamPlayer2D>("DroneVoice0");
            pool.BeginFrame();
            pool.Submit(0, listener.Position);
            pool.EndFrame();
            var clip = voice.Stream;
            Assert.That(sound.Streams, Does.Contain(clip));
            Assert.That(voice.Bus.ToString(), Is.EqualTo("Abilities"));
            Assert.That(voice.Playing, Is.True);

            var center = listener.Position + Vector2.Right * 100;
            voice.Stop();
            pool.BeginFrame();
            pool.Submit(0, center);
            pool.EndFrame();
            Assert.That(voice.Playing, Is.True);
            Assert.That(voice.Stream, Is.Not.SameAs(clip));
            clip = voice.Stream;
            center += Vector2.Right * 20;
            pool.BeginFrame();
            for (var i = 1; i <= DroneSoundPool.Capacity; i++) pool.Submit(i, center + Vector2.Down * i);
            pool.Submit(0, center);
            pool.EndFrame();
            Assert.That(voice.GlobalPosition, Is.EqualTo(center));
            Assert.That(voice.Stream, Is.SameAs(clip));
            Assert.That(viewport.GetChildCount(), Is.EqualTo(DroneSoundPool.Capacity + 1));

            pool.BeginFrame();
            pool.Submit(0, Vector2.Zero);
            pool.EndFrame();
            for (var i = 0; i < DroneSoundPool.Capacity; i++)
                Assert.That(viewport.GetNode<AudioStreamPlayer2D>("DroneVoice" + i).Stream, Is.Null);
            pool.BeginFrame();
            pool.Submit(0, center);
            pool.EndFrame();
            pool.Clear();
            Assert.That(voice.Stream, Is.Null);
        }
        finally { viewport.Free(); }
    }

    [Test]
    public void LandingAndTakeOffPlayOnceAtTheAssignedHub()
    {
        using var context = new TestSessionContext();
        var station = context.SpawnAndDock("trading_station", out var tick);
        var ship = context.GameWorld.Players[1].ControlledShip!;
        var hub = station.GetHubPosition(ship.Docking.HubIndex);
        var sounds = GameplayDefinitions.Current.SoundEffects;
        var shutdown = context.SceneWorld.GetNode<AudioStreamPlayer2D>("ShipSounds/SystemVoice0");
        var landing = context.SceneWorld.GetNode<AudioStreamPlayer2D>("ShipSounds/SystemVoice1");
        var takeOff = context.SceneWorld.GetNode<AudioStreamPlayer2D>("ShipSounds/SystemVoice2");
        Assert.That(shutdown.Stream.ResourcePath, Is.EqualTo(sounds.WeaponSystemToggle.SoundPaths[0]));
        Assert.That(landing.Stream.ResourcePath, Is.EqualTo(sounds.Landing.SoundPaths[0]));
        Assert.That(landing.GlobalPosition, Is.EqualTo(hub));
        context.GameWorld.StepStationDocking(new(tick + 1));
        Assert.That(takeOff.Stream, Is.Null);
        Assert.That(context.GameSession.NetworkManager.RequestStationLiftoff(), Is.True);
        Assert.That(takeOff.Stream.ResourcePath, Is.EqualTo(sounds.TakeOff.SoundPaths[0]));
        Assert.That(takeOff.GlobalPosition, Is.EqualTo(hub));
        Assert.That(context.GameWorld.TryLiftOff(ship), Is.EqualTo(StationDockingResult.InvalidState));
        Assert.That(context.SceneWorld.GetNode<AudioStreamPlayer2D>("ShipSounds/SystemVoice3").Stream, Is.Null);
    }

    [Test]
    public void SystemVoicesFollowDowntimeAndClearWithoutReplayingTransitions()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var network = new NetworkManager { GameWorld = world };
        var effects = new ShipSoundPresentation();
        world.AddChild(effects);
        try
        {
            effects.Initialize(network);
            var sounds = GameplayDefinitions.Current.SoundEffects;
            var ship = world.Entities[world.ApproveSpawn(1, PlayerStartupData.Create()).EntityId];
            var runtime = ship.ShipRuntime;
            var first = effects.GetNode<AudioStreamPlayer2D>("SystemVoice0");
            var loop = effects.GetNode<AudioStreamPlayer2D>("RechargeVoice0");
            Assert.That(first.Bus.ToString(), Is.EqualTo("Abilities"));
            Assert.That(loop.Bus, Is.EqualTo(first.Bus));
            Assert.That(first.VolumeDb, Is.EqualTo(-16f));
            Assert.That(loop.VolumeDb, Is.EqualTo(first.VolumeDb));
            Assert.That(first.Stream, Is.Null);
            runtime.SetShieldCurrent(0);
            Assert.That(first.Stream.ResourcePath, Is.EqualTo(sounds.ShieldDown.SoundPaths[0]));
            Assert.That(loop.Stream.ResourcePath, Is.EqualTo(sounds.ShieldRecharge.SoundPaths[0]));
            Assert.That(loop.Playing, Is.True);
            ship.ShipPresentation.Present(new Vector2(30, 50), 0);
            loop.Stop();
            effects._Process(.02);
            Assert.That(loop.GlobalPosition, Is.EqualTo(ship.DisplayedPosition));
            Assert.That(loop.Playing, Is.True);
            ship.ShipPresentation.UpdateEngine(.3);
            var engine = ship.ShipPresentation.Visuals.GetNode<AudioStreamPlayer2D>("EngineIdle");
            Assert.That(engine.Playing, Is.True);
            network.ClearShotPresentation(Guid.NewGuid(), 5);
            Assert.That(engine.Playing, Is.False);
            Assert.That(first.Stream, Is.Null);
            Assert.That(loop.Playing, Is.True);
            runtime.AdvanceResources(runtime.ShieldDowntimeDeadline);
            Assert.That(first.Stream.ResourcePath, Is.EqualTo(sounds.ShieldUp.SoundPaths[0]));
            Assert.That(loop.Playing, Is.False);
            Assert.That(loop.Stream, Is.Null);
            Assert.That(effects.IsProcessing(), Is.False);
            Assert.That(runtime.TryToggleWeaponSystems(runtime.AuthoritativeTick), Is.True);
            Assert.That(runtime.TryToggleWeaponSystems(runtime.WeaponReactivationTick), Is.True);
            for (var i = 1; i <= 2; i++)
            {
                var toggle = effects.GetNode<AudioStreamPlayer2D>("SystemVoice" + i);
                Assert.That(toggle.Bus.ToString(), Is.EqualTo("Weapons"));
                Assert.That(toggle.Stream.ResourcePath, Is.EqualTo(sounds.WeaponSystemToggle.SoundPaths[0]));
                Assert.That(toggle.GlobalPosition, Is.EqualTo(ship.DisplayedPosition));
            }
            runtime.SetShieldCurrent(0);
            Assert.That(loop.Playing, Is.True);
            world.Despawn(1);
            Assert.That(loop.Stream, Is.Null);
        }
        finally { effects.Free(); network.Free(); }
    }

    [Test]
    public void ShipSignalsOnlyCommittedChangesAndCancelsRechargeOnDeathAndDespawn()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var shields = new List<ShieldSoundState>();
        var toggles = new List<Vector2>();
        world.ShieldStateChanged += (_, _, state) => shields.Add(state);
        world.WeaponSystemsToggled += toggles.Add;
        var ship = world.Entities[world.ApproveSpawn(1, PlayerStartupData.Create()).EntityId];
        var runtime = ship.ShipRuntime;
        Assert.That(runtime.TryToggleWeaponSystems(1), Is.True);
        Assert.That(runtime.TryToggleWeaponSystems(2), Is.False);
        Assert.That(runtime.TryToggleWeaponSystems(runtime.WeaponReactivationTick), Is.True);
        Assert.That(toggles, Is.EqualTo(new[] { ship.DisplayedPosition, ship.DisplayedPosition }));
        runtime.ResolveDamage(1);
        Assert.That(shields, Is.Empty);
        runtime.SetShieldCurrent(0);
        runtime.AdvanceResources(runtime.ShieldDowntimeDeadline - 1);
        Assert.That(shields, Is.EqualTo(new[] { ShieldSoundState.Down, ShieldSoundState.Recharging }));
        runtime.AdvanceResources(runtime.ShieldDowntimeDeadline);
        runtime.AdvanceResources(runtime.AuthoritativeTick + 1);
        Assert.That(shields, Is.EqualTo(new[] { ShieldSoundState.Down, ShieldSoundState.Recharging, ShieldSoundState.Up }));
        shields.Clear();
        runtime.SetShieldCurrent(0);
        runtime.SetHealthCurrent(0);
        ship.ResetForRespawn(Vector2.Zero, 0);
        Assert.That(shields, Is.EqualTo(new[] { ShieldSoundState.Down, ShieldSoundState.Recharging, ShieldSoundState.Silent }));
        shields.Clear();
        runtime.SetShieldCurrent(0);
        world.Despawn(1);
        Assert.That(shields, Is.EqualTo(new[] { ShieldSoundState.Down, ShieldSoundState.Recharging, ShieldSoundState.Silent }));
    }

    [Test]
    public void DisruptionHasNoRechargeLoopAndWeaponPowerToggleRevealsCloakedEnemy()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Entities[world.ApproveSpawn(2, PlayerStartupData.Create()).EntityId];
        var runtime = ship.ShipRuntime;
        runtime.SetFaction(2);
        runtime.AdvanceResources(0);
        var shields = new List<ShieldSoundState>();
        var toggles = 0;
        world.ShieldStateChanged += (_, _, state) => shields.Add(state);
        world.WeaponSystemsToggled += _ => toggles++;
        var disrupted = GameplayDefinitions.Current.Conditions.GetById("disrupted");
        runtime.SetCondition(disrupted, true);
        runtime.SetCondition(disrupted, false);
        Assert.That(shields, Is.EqualTo(new[] { ShieldSoundState.Down, ShieldSoundState.Up }));
        shields.Clear();
        runtime.StartCloak("cloak", 1, 40, 360, 1, null);
        Assert.That(runtime.IsCloaked, Is.True);
        Assert.That(runtime.TryToggleWeaponSystems(0), Is.False);
        Assert.That(runtime.IsCloaked, Is.True);
        Assert.That(toggles, Is.Zero);
        Assert.That(runtime.TryToggleWeaponSystems(2), Is.True);
        Assert.That(runtime.IsCloaked, Is.False);
        Assert.That(toggles, Is.EqualTo(1));
        Assert.That(shields, Is.Empty);
    }

    [Test]
    public void ShipBaselineStartsOnlyOngoingRechargeAndDeltasPlayOnce()
    {
        using var host = new TestWorldContext(new DevelopmentLoadout());
        using var client = new TestWorldContext(authoritative: false);
        host.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
        client.GameWorld.ApplyTopology(host.GameWorld.CaptureTopology());
        var source = host.GameWorld.Players[1].ControlledShip!.ShipRuntime;
        var ship = client.GameWorld.Players[1].ControlledShip!;
        var shields = new List<ShieldSoundState>();
        var toggles = 0;
        client.GameWorld.ShieldStateChanged += (sender, _, state) =>
        {
            Assert.That(sender, Is.SameAs(ship));
            shields.Add(state);
        };
        client.GameWorld.WeaponSystemsToggled += _ => toggles++;
        Assert.That(source.TryToggleWeaponSystems(1), Is.True);
        source.SetShieldCurrent(0);
        using var row = GameplaySnapshotCodec.Encode(ship.EntityId, source.CaptureForSync());
        using var rows = new Godot.Collections.Array { row };
        Assert.That(GameplaySnapshotCodec.TryDecode(rows, GameplayDefinitions.Current, out var baseline), Is.True);
        Assert.That(ship.ApplyGameplaySyncState(baseline[0], presentDestruction: false), Is.True);
        Assert.That(toggles, Is.Zero);
        Assert.That(shields, Is.EqualTo(new[] { ShieldSoundState.Recharging }));
        source.AdvanceResources(source.ShieldDowntimeDeadline);
        Assert.That(source.TryToggleWeaponSystems(Math.Max(source.AuthoritativeTick, source.WeaponReactivationTick)), Is.True);
        var delta = source.CaptureForSync();
        Assert.That(ship.ApplyGameplaySyncState(delta), Is.True);
        Assert.That(ship.ApplyGameplaySyncState(delta), Is.False);
        Assert.That(shields, Is.EqualTo(new[] { ShieldSoundState.Recharging, ShieldSoundState.Up }));
        Assert.That(toggles, Is.EqualTo(1));
    }

    [Test]
    public void SpendingTheLastStationEnergyDropsShieldProtectionOnHostAndReplica()
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        var world = host.GameWorld;
        TestWorldContext.InstallPirateStations(world, 1);
        var station = world.SpaceStations[0];
        var replica = client.GameWorld;
        replica.InstallUniverse(world.Universe!);
        Assert.That(replica.ApplySpaceStations(world.CaptureSpaceStations(), true), Is.True);
        var hostStates = new List<ShieldSoundState>();
        var clientStates = new List<ShieldSoundState>();
        world.ShieldStateChanged += (_, _, state) => hostStates.Add(state);
        replica.ShieldStateChanged += (_, _, state) => clientStates.Add(state);
        var revision = station.Revision;
        Assert.That(world.TrySpendStationEnergy(station, station.Runtime.Energy), Is.True);
        Assert.That(world.TrySpendStationEnergy(station, 1), Is.False);
        Assert.That(station.Revision, Is.EqualTo(revision + 1));
        Assert.That(station.Runtime.Shield, Is.Positive);
        Assert.That(replica.ApplySpaceStations(world.CaptureSpaceStations(), false), Is.True);
        Assert.That(replica.SpaceStations[0].Runtime.ShieldProtectionAvailable, Is.False);
        Assert.That(hostStates, Is.EqualTo(new[] { ShieldSoundState.Down }));
        Assert.That(clientStates, Is.EqualTo(hostStates));
    }

    [Test]
    public void StationCooldownIsPositionalAndStopsWhenTheStationLeavesTheActiveArea()
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        var world = host.GameWorld;
        TestWorldContext.InstallPirateStations(world, 1);
        var station = world.SpaceStations[0];
        var replica = client.GameWorld;
        replica.InstallUniverse(world.Universe!);
        Assert.That(replica.ApplySpaceStations(world.CaptureSpaceStations(), true), Is.True);
        var hostStates = new List<ShieldSoundState>();
        var clientStates = new List<ShieldSoundState>();
        world.ShieldStateChanged += (sender, position, state) =>
        {
            Assert.That(sender, Is.SameAs(station));
            Assert.That(position, Is.EqualTo(station.Position));
            hostStates.Add(state);
        };
        replica.ShieldStateChanged += (_, _, state) => clientStates.Add(state);
        world.DamageSpaceStation(station.Id, station.Runtime.Shield, 0);
        Assert.That(replica.ApplySpaceStations(world.CaptureSpaceStations(), false), Is.True);
        Assert.That(hostStates, Is.EqualTo(new[] { ShieldSoundState.Down, ShieldSoundState.Recharging }));
        Assert.That(clientStates, Is.EqualTo(hostStates));
        world.StepSpaceStations(new SimulationStep(1));
        Assert.That(replica.ApplySpaceStations(world.CaptureSpaceStations(), false), Is.True);
        Assert.That(hostStates, Is.EqualTo(new[] { ShieldSoundState.Down, ShieldSoundState.Recharging, ShieldSoundState.Silent }));
        Assert.That(clientStates, Is.EqualTo(hostStates));
    }
}
