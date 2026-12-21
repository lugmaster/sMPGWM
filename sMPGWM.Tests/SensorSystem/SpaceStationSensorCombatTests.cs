using sMPGWM.Scripts.AbilitySystem;
using Godot;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;
using sMPGWM.Tests.UniverseSystem;

namespace sMPGWM.Tests.SensorSystem;

[Category("Godot")]
public sealed class SpaceStationSensorCombatTests
{
    private static SpaceStationInstance InstallStation(GameWorld world)
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var universe = UniverseGenerator.Generate(UniversePreset.Parse(UniverseTestData.ReadPreset()));
        world.InstallUniverse(universe);
        var definition = GameplayDefinitions.Current.SpaceStations.All[0];
        var snapshot = new SpaceStationSnapshot(1, 0, universe.SpawnBodyId, new Vector2(500, 0),
            definition.Health, definition.ShieldCapacity, definition.EnergyStorage, 0, 0, true, false, 1);
        Assert.That(world.ApplySpaceStations([snapshot], true), Is.True);
        return world.SpaceStations[0];
    }

    private static Vector2 PickPoint(GameWorld world, SpaceStationInstance station)
    {
        var points = world.StationAssets!.Get(station.DefinitionIndex).Shapes[0].Points;
        var center = Vector2.Zero;
        foreach (var point in points) center += point;
        return station.Position + center / points.Length;
    }

    [Test]
    public void RocketsCanTrackSelectableStationsInRangeAndHitMultiplePolygonsOnlyOnce()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        var station = InstallStation(world);
        shooter.GlobalPosition = new(-2000, 0);
        Assert.That(ProjectileTarget.Select(world, shooter, -station.Id, null, TargetCategories.Neutral), Is.EqualTo(default(ProjectileTarget)));
        shooter.GlobalPosition = Vector2.Zero;
        Assert.That(ProjectileTarget.Select(world, shooter, -station.Id, null, TargetCategories.Enemy), Is.EqualTo(default(ProjectileTarget)));
        var target = ProjectileTarget.Select(world, shooter, -station.Id, null, TargetCategories.Neutral);
        Assert.That(target.TryGetPosition(world, shooter.EntityId, 1, TargetCategories.Neutral, out var position), Is.True);
        Assert.That(target.TryGetPosition(world, shooter.EntityId, 1, TargetCategories.Allied, out _), Is.False);
        Assert.That(position, Is.EqualTo(station.Position));
        var radius = world.StationAssets!.Get(station.DefinitionIndex).Radius;
        var damage = DamageRequest.Neutral(20);
        var shield = station.Runtime.Shield;
        Assert.That(ProjectileBlast.Apply(world, position, radius, shooter.EntityId, 1,
            TargetCategories.Enemy, TargetCategories.Enemy, null, 0, damage, 0, new ShipController[10], out _), Is.False);
        Assert.That(ProjectileBlast.Apply(world, position, 0, shooter.EntityId, 1,
            TargetCategories.Allied, TargetCategories.None, null, station.Id, damage, 0, new ShipController[10], out _), Is.False);
        Assert.That(station.Runtime.Shield, Is.EqualTo(shield));
        Assert.That(ProjectileBlast.Apply(world, position, radius, shooter.EntityId, 1,
            TargetCategories.Enemy, TargetCategories.Neutral, null, 0, damage, 0, new ShipController[10], out _), Is.False);
        Assert.That(station.Runtime.Shield, Is.EqualTo(shield - 20));
        Assert.That(ProjectileBlast.Apply(world, PickPoint(world, station), 1, shooter.EntityId, 1,
            TargetCategories.Neutral, TargetCategories.Enemy, null, station.Id, damage, 0, new ShipController[10], out _), Is.True);
        Assert.That(station.Runtime.Shield, Is.EqualTo(shield - 40));
        world.DamageSpaceStation(station.Id, 100000, 0);
        Assert.That(target.TryGetPosition(world, shooter.EntityId, 1, TargetCategories.Neutral, out _), Is.False);
        Assert.That(ProjectileTarget.Select(world, shooter, -station.Id, null, TargetCategories.Neutral), Is.EqualTo(default(ProjectileTarget)));
    }

    [Test]
    public void DirectSelectionShowsStationStatsAndIconAndClearsOnUnload()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var observer = world.Players[1].ControlledShip!;
        observer.GlobalPosition = Vector2.Zero;
        var station = InstallStation(world);
        using var sensors = new ShipSensorController(world);
        sensors.Bind(observer);
        var scanner = GD.Load<PackedScene>("res://scenes/ui/player_hud/scanner_control.tscn").Instantiate<ScannerControl>();
        world.AddChild(scanner);
        try
        {
            scanner.Size = new Vector2(256, 256);
            scanner.Bind(sensors, null);
            Assert.That(scanner.Visible, Is.False);
            sensors.SelectAt(PickPoint(world, station));
            scanner._Process(.1);
            Assert.That(scanner.IsVisibleInTree(), Is.True);
            Assert.That(sensors.SelectedTarget?.Station, Is.SameAs(station));
            Assert.That(sensors.ScanTarget, Is.Null);
            Assert.That(sensors.ContactCount, Is.Zero);
            var image = scanner.GetNode<TextureRect>("ScannerImage");
            var icon = scanner.GetNode<TextureRect>("ScannerImage/TargetIcon");
            var stats = scanner.GetNode<Label>("Stats");
            Assert.That(image.Texture, Is.SameAs(world.StationAssets!.Get(0).Texture));
            Assert.That(icon.Texture, Is.SameAs(station.Definition.Icon!.IconTexture));
            Assert.That(icon.Visible, Is.True);
            Assert.That(stats.Text, Does.Contain("Trading Station (Neutral)").And.Contain("Health 1500/1500").And.Contain("Shield 1000/1000"));
            Assert.That(stats.Text, Does.Not.Contain("Energy").And.Not.Contain("Speed"));
            world.DamageSpaceStation(station.Id, 1200, 0);
            scanner._Process(.1);
            Assert.That(stats.Text, Does.Contain("Health 1300/1500").And.Contain("Shield 0/1000"));
            var ship = world.SpawnEntity(new EntitySpawnRecord("00000000000000000000000000000002", "fighter", new Vector2(-500, 0), 0, Vector2.Zero));
            sensors.SelectAt(ship.DisplayedPosition);
            Assert.That(icon.Visible, Is.False);
            Assert.That(icon.Texture, Is.Null);
            sensors.SelectAt(PickPoint(world, station));
            scanner._Process(.1);
            Assert.That(icon.Visible, Is.True);
            var inactive = SpaceStationSnapshot.Capture(station) with { Active = false, Revision = station.Revision + 1 };
            Assert.That(world.ApplySpaceStations([inactive], false), Is.True);
            sensors.Refresh();
            Assert.That(sensors.SelectedTarget, Is.Null);
            Assert.That(scanner.Visible, Is.False);
            Assert.That(image.Texture, Is.Null);
            Assert.That(icon.Visible, Is.False);
        }
        finally { scanner.Free(); }
    }

    [Test]
    public void PirateStationIsMarkedHostileAndShowsItsSharedBatteryInScannerDetails()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        TestWorldContext.InstallPirateStations(world, 1);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var observer = world.Players[1].ControlledShip!;
        var station = world.SpaceStations[0];
        observer.Teleport(station.Position + Vector2.Right * 500, 0, Vector2.Zero);
        using var sensors = new ShipSensorController(world);
        sensors.Bind(observer);
        var scanner = GD.Load<PackedScene>("res://scenes/ui/player_hud/scanner_control.tscn").Instantiate<ScannerControl>();
        world.AddChild(scanner);
        try
        {
            scanner.Bind(sensors, null);
            sensors.SelectAt(PickPoint(world, station));
            scanner._Process(.1);
            Assert.That(SensorPalette.StationColor(observer.ShipRuntime.FactionId, station.Definition.FactionId),
                Is.EqualTo(ShipRelationPalette.Hostile));
            Assert.That(scanner.GetNode<Label>("Stats").Text, Does.Contain("Pirate Station T2 (Hostile)"));
            Assert.That(station.Runtime.TrySpendEnergy(8), Is.True);
            scanner._Process(.1);
            Assert.That(scanner.GetNode<Label>("DetailsPanel/Scroll/Details").Text, Does.Contain("Energy 92/100"));
        }
        finally { scanner.Free(); }
    }

    [Test]
    public void HitscanRecognizesStructureAndWeaponDamageUsesStationShield()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.EnrollPlayer(1, "test:laser");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        shooter.GlobalPosition = Vector2.Zero;
        var station = InstallStation(world);
        SpaceStationBody? body = null;
        foreach (var child in world.GetNode("SpaceStationPool").GetChildren())
            if (child is SpaceStationBody candidate && candidate.StationInstanceId == station.Id) body = candidate;
        Assert.That(body, Is.Not.Null);
        var shape = PhysicsServer2D.CircleShapeCreate();
        using var query = new HitscanQuery();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            // Install a synchronous surface; scene shape changes settle on the next engine frame.
            PhysicsServer2D.ShapeSetData(shape, 60f);
            PhysicsServer2D.BodyAddShape(body!.GetRid(), shape);
            PhysicsServer2D.BodySetState(body.GetRid(), PhysicsServer2D.BodyState.Transform, new Transform2D(0, station.Position));
            query.Prepare(world, shooter, TargetCategories.Enemy);
            Assert.That(query.Cast(Vector2.Zero, new Vector2(1000, 0)).Hit, Is.False);
            query.Prepare(world, shooter, TargetCategories.Neutral);
            var hit = query.Cast(Vector2.Zero, new Vector2(1000, 0));
            Assert.That(hit.StationInstanceId, Is.EqualTo(station.Id));
            Assert.That(hit.Target, Is.Null);
            Assert.That(hit.AsteroidInstanceId, Is.Zero);
            var equipment = shooter.EquipmentController;
            var slot = equipment.FindSlot("weapon_2");
            Support.ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, slot);
            Support.ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, slot, "laser_mk2");
            equipment.ApplyWeaponGroupDefinition(["weapon_2"], []);
            var stats = shooter.ShipRuntime.BaseStats;
            shooter.ShipRuntime.ApplyConfiguration(stats with { EnergyProduction = 1200 + stats.EnergyConsumption },
                shooter.ShipRuntime.InstalledShipConfiguration);
            shooter.ShipRuntime.AdvanceResources(0);
            shooter.ShipRuntime.ApplyConfiguration(stats, shooter.ShipRuntime.InstalledShipConfiguration);
            weapons.EntityIndex = _ => 0;
            var session = Guid.NewGuid();
            weapons.Session = () => session;
            AcceptedShot? accepted = null;
            weapons.Accepted = shot => accepted = shot;
            using var sensors = new ShipSensorController(world);
            sensors.Bind(shooter);
            var point = PickPoint(world, station);
            Assert.That(sensors.IsProtectedAt(point), Is.True);
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, shooter.EquipmentController.Revision)
                { WeaponTarget = -station.Id });
            weapons.Step(0, _ => true);
            Assert.That(accepted.HasValue, Is.False);
            shooter.ShipRuntime.SetAttackPermissions(TargetCategories.Allied);
            weapons.Step(1, _ => true);
            Assert.That(accepted.HasValue, Is.False);
            shooter.ShipRuntime.SetAttackPermissions(TargetCategories.Neutral);
            Assert.That(sensors.IsProtectedAt(point), Is.False);
            weapons.Step(2, _ => true);
            Assert.That(accepted.HasValue, Is.True);
            Assert.That(accepted!.Value.ShieldContact, Is.True);
            Assert.That(station.Runtime.Shield, Is.LessThan(station.Definition.ShieldCapacity));
            Assert.That(station.Runtime.Health, Is.EqualTo(station.Definition.Health));
            Assert.That(body.Position, Is.EqualTo(station.Position));
            Assert.That(world.RequestLandingPermission(shooter, station.Id, 2), Is.EqualTo(StationDockingResult.Granted));
            var warnings = new List<(int, long)>();
            world.StationCeaseFire += (peer, id) => warnings.Add((peer, id));
            weapons.Step(12, _ => true);
            Assert.That(warnings, Is.Empty);
            weapons.Step(22, _ => true);
            Assert.That(warnings, Is.EqualTo(new[] { (1, station.Id) }));
            Assert.That(shooter.Docking.HasPermission, Is.False);
            Assert.That(world.RequestLandingPermission(shooter, station.Id, 23), Is.EqualTo(StationDockingResult.FineDue));
            sensors.SelectAt(PickPoint(world, station));
            world.DamageSpaceStation(station.Id, 100000, 23 * SimulationTiming.DeltaSeconds);
            sensors.Refresh();
            Assert.That(station.Runtime.Destroyed, Is.True);
            Assert.That(sensors.SelectedTarget, Is.Null);
            Assert.That(world.PickSpaceStation(station.Position), Is.Null);
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }
}
