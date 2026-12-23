using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.VfxSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class TurretSimulationTests
{
    private static WeaponSimulation CreateSimulation(GameWorld world, AbilityRuntime abilities, List<AcceptedShot> shots)
    {
        var session = Guid.NewGuid();
        return new WeaponSimulation(world, abilities) { EntityIndex = _ => 1, Session = () => session, Accepted = shots.Add };
    }

    private static ShipController InstallTarget(GameWorld world)
    {
        TestWorldContext.InstallPirateStations(world, 1);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var target = world.Players[1].ControlledShip!;
        target.GlobalPosition = world.SpaceStations[0].Position + Vector2.Right * 500;
        return target;
    }

    private static void AssertPresentedAim(GameWorld world, AcceptedShot shot, Sprite2D barrel, ShipController? ship = null)
    {
        var network = new NetworkManager { GameWorld = world, NetworkStartupData = new(NetworkRole.Host, NetworkType.Lan, 10, 1000) };
        var effects = new ShotPresentationController();
        var binding = new WeaponPresentationBinding();
        world.AddChild(network);
        world.AddChild(effects);
        world.AddChild(binding);
        if (ship != null) Assert.That(network.GetNetworkEntityIndex(ship.EntityId), Is.EqualTo(shot.TurretOwner));
        var assets = VfxAssetProvider.Current;
        effects.Initialize(assets);
        binding.Initialize(network, effects);
        var packet = ShotEventCodec.Encode([shot], assets.WeaponProfileCount);
        var decoded = new AcceptedShot[1];
        Assert.That(ShotEventCodec.TryDecode(packet, decoded, assets.WeaponProfileCount, out _), Is.True);
        effects.Enqueue(decoded[0]);
        var angle = (shot.Endpoint - shot.Origin).Angle();
        barrel.GlobalRotation = angle + 1;
        effects.Advance(shot.Tick, shot.Tick - 1);
        Assert.That(Mathf.AngleDifference(angle, barrel.GlobalRotation), Is.EqualTo(1).Within(.0001));
        effects.Advance(shot.Tick, shot.Tick);
        Assert.That(Mathf.AngleDifference(angle, barrel.GlobalRotation), Is.EqualTo(0).Within(.0001));
        Assert.That(effects.MuzzleMetrics(shot.Profile).Active, Is.EqualTo(1));
    }

    [Test]
    public void PirateLasersAimFromTheSpritePivotsAndShareStationPower()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var target = InstallTarget(world);
        var station = world.SpaceStations[0];
        var energy = station.Runtime.Energy;
        var revision = station.Revision;
        var shield = target.ShipRuntime.Shield.Current;
        var shots = new List<AcceptedShot>();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = CreateSimulation(world, abilities, shots);
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            PhysicsServer2D.ShapeSetData(shape, 30f);
            target.ForceUpdateTransform();
            PhysicsServer2D.BodySetMode(target.GetRid(), PhysicsServer2D.BodyMode.Static);
            PhysicsServer2D.BodyAddShape(target.GetRid(), shape);
            PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, target.GlobalTransform);
            target.ShipPresentation.Snap();
            world.StationPool!.AimTurrets(world);
            weapons.Step(1, _ => true);
            Assert.That(shots, Has.Count.EqualTo(4));
            Assert.That(station.Runtime.Energy, Is.EqualTo(energy - 8));
            Assert.That(station.Revision, Is.EqualTo(revision + 4));
            Assert.That(target.ShipRuntime.Shield.Current, Is.EqualTo(shield - 24));
            var ids = new HashSet<ulong>();
            for (var i = 0; i < shots.Count; i++)
            {
                var shot = shots[i];
                var sprite = world.StationPool.ActiveBody(0).GetNode<Sprite2D>("Turret" + i);
                Assert.That(sprite.Position, Is.EqualTo(station.Definition.Presentation.TurretPoints[i]));
                Assert.That(sprite.Offset, Is.EqualTo(new Vector2(-11, -16)));
                Assert.That(sprite.ToGlobal(new Vector2(20, -4.5f)).DistanceTo(shot.Origin), Is.LessThan(.1));
                Assert.That(shot.IsTurret && shot.Hit && shot.ShieldContact, Is.True);
                Assert.That(shot.Profile, Is.EqualTo(GameplayDefinitions.Current.WeaponPresentations.GetById("laser_standard").Index));
                Assert.That(ids.Add(shot.Item), Is.True);
            }
            weapons.Step(12, _ => true);
            Assert.That(shots, Has.Count.EqualTo(4));
            weapons.Step(13, _ => true);
            Assert.That(shots, Has.Count.EqualTo(8));
            Assert.That(shots[4].Muzzle, Is.EqualTo(1));
            Assert.That(shots[4].Sequence, Is.EqualTo(2));
            Assert.That(shots[7].TurretOwner, Is.EqualTo(-station.Id));
            AssertPresentedAim(world, shots[7], world.StationPool.ActiveBody(0).GetNode<Sprite2D>("Turret3"));
            Assert.That(station.Runtime.TrySpendEnergy(station.Runtime.Energy), Is.True);
            weapons.Step(25, _ => true);
            Assert.That(shots, Has.Count.EqualTo(8));
            station.Runtime.Refresh(1);
            weapons.Step(60, _ => true);
            Assert.That(shots, Has.Count.EqualTo(12));
            world.DamageSpaceStation(station.Id, 99999, 1);
            weapons.Step(72, _ => true);
            Assert.That(shots, Has.Count.EqualTo(12));
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }

    [Test]
    public void PirateStationT2SustainsAllFourLasersWhileRegeneratingShields()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var target = InstallTarget(world);
        var station = world.SpaceStations[0];
        var shots = new List<AcceptedShot>();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = CreateSimulation(world, abilities, shots);
        Assert.That(station.Definition.Id, Is.EqualTo("pirate_station_t2"));
        station.Runtime.Damage(180, 0);
        for (var tick = 1; tick <= 900; tick++)
        {
            station.Runtime.Refresh(tick / 60d);
            target.ShipRuntime.SetShieldCurrent(target.ShipRuntime.Shield.Capacity);
            weapons.Step(tick, _ => true);
        }
        Assert.That(shots, Has.Count.EqualTo(4 * 5 * 15));
        Assert.That(station.Runtime.Shield, Is.EqualTo(170).Within(1e-9));
        Assert.That(station.Runtime.Energy, Is.EqualTo(station.Definition.EnergyStorage).Within(1e-9));
    }

    [Test]
    public void TurretsOnlyEngageLivingHostileShipsInRangeOnTheHost()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var target = InstallTarget(world);
        var station = world.SpaceStations[0];
        var shots = new List<AcceptedShot>();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = CreateSimulation(world, abilities, shots);
        target.ShipRuntime.SetFaction(station.Definition.FactionId);
        weapons.Step(1, _ => true);
        target.ShipRuntime.SetFaction(0);
        weapons.Step(2, _ => true);
        target.ShipRuntime.SetFaction(1);
        var range = (float)station.Definition.Turrets[0].Range;
        target.GlobalPosition = station.Position + Vector2.Right * (range + 50);
        weapons.Step(3, _ => true);
        target.GlobalPosition = station.Position + Vector2.Right * 500;
        world.AuthoritativeItems = false;
        weapons.Step(4, _ => true);
        world.AuthoritativeItems = true;
        var inactive = SpaceStationSnapshot.Capture(station) with { Active = false, Revision = station.Revision + 1 };
        Assert.That(world.ApplySpaceStations([inactive], false), Is.True);
        weapons.Step(5, _ => true);
        Assert.That(shots, Is.Empty);
        Assert.That(station.Runtime.Energy, Is.EqualTo(station.Definition.EnergyStorage));
        Assert.That(world.ApplySpaceStations([inactive with { Active = true, Revision = station.Revision + 1 }], false), Is.True);
        weapons.Step(6, _ => true);
        Assert.That(shots, Has.Count.EqualTo(4));
        target.ShipRuntime.SetHealthCurrent(0);
        weapons.Step(18, _ => true);
        Assert.That(shots, Has.Count.EqualTo(4));
    }

    [Test]
    public void EachMountAcquiresTheNearestVisibleHostile()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        var target = InstallTarget(world);
        var station = world.SpaceStations[0];
        var near = world.SpawnHostileShip("alien_fighter", station.Position + Vector2.Up * 300, 0, 1);
        var pivot = station.Position + station.Definition.Presentation.TurretPoints[0];
        var range = station.Definition.Turrets[0].Range;
        Assert.That(MountedTurrets.TryAim(world, pivot, 2, range, false, out var selected), Is.True);
        Assert.That(selected, Is.EqualTo(near.GlobalPosition));
        near.ShipRuntime.StartCloak("cloak", 1, 40, 0, 0, null);
        Assert.That(near.ShipRuntime.IsCloaked, Is.True);
        Assert.That(MountedTurrets.TryAim(world, pivot, 2, range, false, out selected), Is.True);
        Assert.That(selected, Is.EqualTo(target.GlobalPosition));
    }

    [Test]
    public void RestoredTurretsKeepCooldownIdentityAndMuzzleSequence()
    {
        RestoredWorldState saved;
        var shots = new List<AcceptedShot>();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using (var context = new TestWorldContext(new DevelopmentLoadout()))
        {
            var world = context.GameWorld;
            InstallTarget(world);
            using var weapons = CreateSimulation(world, abilities, shots);
            weapons.Step(1, _ => true);
            saved = world.CaptureState(1, 0);
            weapons.Step(13, _ => true);
        }
        using var restored = new TestWorldContext();
        restored.GameWorld.RestoreState(saved);
        using var resumed = CreateSimulation(restored.GameWorld, abilities, shots);
        resumed.Step(12, _ => true);
        Assert.That(resumed.AcceptedCount, Is.Zero);
        resumed.Step(13, _ => true);
        Assert.That(resumed.AcceptedCount, Is.EqualTo(4));
        Assert.That(shots[8].Item, Is.EqualTo(shots[0].Item));
        Assert.That(shots[8].Sequence, Is.EqualTo(2));
        Assert.That(shots[8].Muzzle, Is.EqualTo(1));
    }

    [Test]
    public void ShipMountRotatesWithItsHullAndAimsIndependentlyOfFireInput()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var target = world.Players[1].ControlledShip!;
        target.GlobalPosition = new Vector2(10500, 10010);
        var data = GameplayDefinitions.Current;
        var presentation = ShipPresentationDefinition.Parse(JObject.Parse("""
            { "Id": "turret_ship", "TexturePath": "res://assets/mocks/ship_hostile_reference.png",
              "EngineMode": "simple", "EngineCruisingId": "engine_d_med",
              "ColliderType": "provided", "ColliderPoints": [[-10,-10],[10,-10],[10,10],[-10,10]],
              "WeaponFixturePoints": [[0,0]], "ToolFixturePoint": [0,0], "TurretPoints": [[10,0]] }
            """), _ => true, data.Explosions, data.SoundEffects);
        ShipPreparation.Prepare([presentation]);
        var source = data.Ships.GetById("alien_fighter");
        var definition = new ShipDefinition("turret_ship", "", presentation, new(), source.Mass, source.Health)
        {
            Enemy = source.Enemy, Mechanical = true, Turrets = [data.Ships.GetById("alien_destroyer").Turrets[0]]
        };
        var ship = ShipFactory.Create(definition, Guid.NewGuid().ToString("N"), new Vector2(10000, 10000),
            Mathf.Pi / 2, Vector2.Zero, world.ItemStore, true);
        world.PublishEntity(ship);
        ship.ShipRuntime.SetFaction(2);
        ship.ShipRuntime.SetEnemyCombat(true);
        var energy = ship.ShipRuntime.Energy.Current;
        var shots = new List<AcceptedShot>();
        using var abilities = new AbilityRuntime(data);
        using var weapons = CreateSimulation(world, abilities, shots);
        weapons.Step(1, _ => true);
        Assert.That(shots, Has.Count.EqualTo(1));
        Assert.That(shots[0].Origin.DistanceTo(new Vector2(10020, 10005.5f)), Is.LessThan(.01));
        Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(energy - 2));
        Assert.That(ship.ShipPresentation.Turrets, Is.Not.Null);
        AssertPresentedAim(world, shots[0], ship.GetNode<Sprite2D>("ShipVisuals/Turret0"), ship);
    }
}
