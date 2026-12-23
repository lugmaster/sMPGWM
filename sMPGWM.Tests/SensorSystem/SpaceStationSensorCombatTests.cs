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

    private static void AddStationSurface(SpaceStationBody body, Rid shape)
    {
        // Scene shape changes settle on the next engine frame.
        PhysicsServer2D.ShapeSetData(shape, 60f);
        PhysicsServer2D.BodyAddShape(body.GetRid(), shape);
        PhysicsServer2D.BodySetState(body.GetRid(), PhysicsServer2D.BodyState.Transform, body.GlobalTransform);
    }

    private static void AddShipSurface(ShipController target, Rid shape)
    {
        PhysicsServer2D.BodySetMode(target.GetRid(), PhysicsServer2D.BodyMode.Static);
        PhysicsServer2D.BodyAddShape(target.GetRid(), shape);
        PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, target.GlobalTransform);
    }

    private static void EquipProjectileWeapon(ShipController shooter, string weapon)
    {
        var equipment = shooter.EquipmentController;
        var slot = equipment.FindSlot("weapon_2");
        var upgrade = equipment.FindSlot("hightech_slot_1");
        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, slot, upgrade);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, upgrade, "heavy_weapon_upgrade");
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, slot, weapon);
        equipment.ApplyWeaponGroupDefinition(["weapon_2"], []);
        shooter.ShipRuntime.CommitConfiguration(0);
    }

    [Test]
    public void RocketsCanTrackSelectableStationsInRangeAndHitMultiplePolygonsOnlyOnce()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        var station = InstallStation(world);
        shooter.GlobalPosition = station.Position - Vector2.Right * ((float)shooter.SensorCapabilities.Range + 1);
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
        var recipients = new ShipController[10];
        bool Blast(float range, TargetCategories direct, TargetCategories area, long hit) =>
            ProjectileBlast.Apply(world, position, range, shooter.EntityId, 1, direct, area, null, hit, damage, 0,
                recipients, out _);

        Assert.That(Blast(radius, TargetCategories.Enemy, TargetCategories.Enemy, 0), Is.False);
        Assert.That(Blast(0, TargetCategories.Allied, TargetCategories.None, station.Id), Is.False);
        Assert.That(station.Runtime.Shield, Is.EqualTo(shield));
        Assert.That(Blast(radius, TargetCategories.Enemy, TargetCategories.Neutral, 0), Is.False);
        Assert.That(station.Runtime.Shield, Is.EqualTo(shield - 20));
        Assert.That(Blast(radius, TargetCategories.Neutral, TargetCategories.Neutral, station.Id), Is.True);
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

    [TestCase(true, true)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void OnlyDestroyedHostileStationsRetargetToTheNearestEnemyShip(bool hostile, bool destroyed)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        if (hostile) TestWorldContext.InstallPirateStations(world, 1);
        else InstallStation(world);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var observer = world.Players[1].ControlledShip!;
        var station = world.SpaceStations[0];
        observer.Teleport(station.Position + Vector2.Right * 500, 0, Vector2.Zero);
        using var sensors = new ShipSensorController(world);
        sensors.Bind(observer);
        sensors.SelectAt(PickPoint(world, station));
        Assert.That(sensors.SelectedTarget?.Station, Is.SameAs(station));
        var enemy = world.SpawnEntity(new EntitySpawnRecord("00000000000000000000000000000002", "fighter",
            observer.GlobalPosition + Vector2.Right * 300, 0, Vector2.Zero));
        enemy.ShipRuntime.SetFaction(2);
        var state = SpaceStationSnapshot.Capture(station) with
        {
            Active = false, Destroyed = destroyed, Health = destroyed ? 0 : station.Runtime.Health,
            Shield = 0, Revision = station.Revision + 1
        };
        Assert.That(world.ApplySpaceStations([state], false), Is.True);
        sensors.Refresh();
        if (hostile && destroyed) Assert.That(sensors.ScanTarget, Is.SameAs(enemy));
        else Assert.That(sensors.SelectedTarget, Is.Null);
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

    [TestCase(0)]
    [TestCase(2)]
    public void FiringFromInsideAnUnselectedStationHitsTheShipBeyondIt(int selection)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        var target = world.Players[2].ControlledShip!;
        var station = InstallStation(world);
        shooter.Teleport(station.Position - shooter.ShipRuntime.WeaponFixturePoints[0], 0, Vector2.Zero);
        shooter.ShipRuntime.SetAttackPermissions(TargetCategories.Neutral);
        target.Teleport(station.Position + Vector2.Right * 300, 0, Vector2.Zero);
        target.ShipRuntime.SetFaction(2);
        target.ShipRuntime.SetShieldCurrent(100);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, abilities)
        {
            Session = Guid.NewGuid,
            EntityIndex = id => id == shooter.EntityId ? 1 : 2,
            ResolveEntity = index => index == 2 ? target.EntityId : null
        };
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            AddStationSurface(world.StationPool!.ActiveBody(0), shape);
            AddShipSurface(target, shape);
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, shooter.EquipmentController.Revision)
                { WeaponTarget = selection });
            weapons.Step(0, _ => true);
            Assert.That(target.ShipRuntime.Shield.Current, Is.LessThan(100));
            Assert.That(station.Runtime.Shield, Is.EqualTo(station.Definition.ShieldCapacity));
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }

    [TestCase(true, TargetCategories.None, true)]
    [TestCase(false, TargetCategories.None, false)]
    [TestCase(false, TargetCategories.Neutral, true)]
    public void RocketHitsShipThroughUnselectedStationAndAppliesSplashPermissions(
        bool hostileStation, TargetCategories permissions, bool expectStationDamage)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        if (hostileStation) TestWorldContext.InstallPirateStations(world, 1);
        else InstallStation(world);
        var station = world.SpaceStations[0];
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        var target = world.Players[2].ControlledShip!;
        EquipProjectileWeapon(shooter, "rocket_launcher_mk1");
        shooter.ShipRuntime.SetAttackPermissions(permissions);
        shooter.Teleport(station.Position - Vector2.Right * 200 - shooter.ShipRuntime.WeaponFixturePoints[0], 0, Vector2.Zero);
        target.Teleport(station.Position + Vector2.Right * 120, 0, Vector2.Zero);
        target.ShipRuntime.SetFaction(2);
        target.ShipRuntime.SetShieldCurrent(100);
        var session = Guid.NewGuid();
        var impact = default(ProjectileEvent);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, abilities)
        {
            Session = () => session,
            EntityIndex = id => id == shooter.EntityId ? 1 : 2,
            ResolveEntity = index => index == 2 ? target.EntityId : null,
            ProjectileChanged = shot => impact = shot
        };
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            AddStationSurface(world.StationPool!.ActiveBody(0), shape);
            AddShipSurface(target, shape);
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, shooter.EquipmentController.Revision)
                { WeaponTarget = 2 });
            weapons.Step(0, _ => true);
            shooter.ClearInput();
            Assert.That(world.Projectiles.Count, Is.EqualTo(1));
            Assert.That(world.Projectiles.Active[0].Target.ShipId, Is.EqualTo(target.EntityId));
            Assert.That(world.Projectiles.Active[0].SelectedStationId, Is.Zero);
            weapons.Step(30, _ => true);
            Assert.That(impact.Kind, Is.EqualTo(ProjectileEventKind.Impact));
            Assert.That(impact.ShieldImpact.Entity, Is.EqualTo(2));
            Assert.That(target.ShipRuntime.Shield.Current, Is.LessThan(100));
            Assert.That(station.Runtime.Shield < station.Definition.ShieldCapacity, Is.EqualTo(expectStationDamage));
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }

    [TestCase("hercules_mk1")]
    [TestCase("rocket_launcher_mk1")]
    public void FlightsFromTheSameShooterKeepTheirOwnStationSelectionAfterTriggerRelease(string weapon)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        var station = InstallStation(world);
        shooter.Teleport(-shooter.ShipRuntime.WeaponFixturePoints[0], 0, Vector2.Zero);
        EquipProjectileWeapon(shooter, weapon);
        shooter.ShipRuntime.SetAttackPermissions(TargetCategories.Neutral);
        var session = Guid.NewGuid();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, abilities) { Session = () => session, EntityIndex = _ => 1 };
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            AddStationSurface(world.StationPool!.ActiveBody(0), shape);
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, shooter.EquipmentController.Revision)
                { WeaponTarget = -station.Id });
            weapons.Step(0, _ => true);
            shooter.ClearInput();
            Assert.That(world.Projectiles.Count, Is.EqualTo(1));
            var aimed = world.Projectiles.Active[0];
            Assert.That(aimed.SelectedStationId, Is.EqualTo(station.Id));
            var stray = aimed with { Sequence = 2, Target = default, SelectedStationId = 0 };
            var state = new RestoredWorldState(0, 0, 0, [], [], projectiles: [stray, aimed, stray with { Sequence = 3 }]);
            world.Projectiles.Restore(state.Projectiles, 0);
            weapons.Step(50, _ => true);
            Assert.That(station.Runtime.Shield, Is.LessThan(station.Definition.ShieldCapacity));
            Assert.That(world.Projectiles.Count, Is.EqualTo(2));
            Assert.That(world.Projectiles.Active[0].Sequence, Is.EqualTo(2));
            Assert.That(world.Projectiles.Active[1].Sequence, Is.EqualTo(3));
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }

    [Test]
    public void HitscanRequiresTheSelectedStationAndAttackPermission()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.EnrollPlayer(1, "test:laser");
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        shooter.GlobalPosition = Vector2.Zero;
        var station = InstallStation(world);
        var body = world.StationPool!.ActiveBody(0);
        Assert.That(body.StationInstanceId, Is.EqualTo(station.Id));
        var shape = PhysicsServer2D.CircleShapeCreate();
        using var query = new HitscanQuery();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            AddStationSurface(body, shape);
            query.Prepare(world, shooter, TargetCategories.Enemy, selectedStationId: station.Id);
            Assert.That(query.Cast(Vector2.Zero, new Vector2(1000, 0)).Hit, Is.False);
            query.Prepare(world, shooter, TargetCategories.Neutral);
            Assert.That(query.Cast(Vector2.Zero, new Vector2(1000, 0)).Hit, Is.False);
            query.Prepare(world, shooter, TargetCategories.Neutral, selectedStationId: station.Id + 1);
            Assert.That(query.Cast(Vector2.Zero, new Vector2(1000, 0)).Hit, Is.False);
            query.Prepare(world, shooter, TargetCategories.Neutral, selectedStationId: station.Id);
            var hit = query.Cast(Vector2.Zero, new Vector2(1000, 0));
            Assert.That(hit.StationInstanceId, Is.EqualTo(station.Id));
            Assert.That(hit.Target, Is.Null);
            Assert.That(hit.AsteroidInstanceId, Is.Zero);
            var equipment = shooter.EquipmentController;
            var slot = equipment.FindSlot("weapon_2");
            Support.ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, slot);
            Support.ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, slot, "laser_mk2");
            equipment.ApplyWeaponGroupDefinition(["weapon_2"], []);
            Assert.That(shooter.ShipRuntime.TryToggleWeaponSystems(0), Is.True);
            Assert.That(world.RequestLandingPermission(shooter, station.Id, 0), Is.EqualTo(StationDockingResult.Granted));
            var start = shooter.ShipRuntime.WeaponReactivationTick;
            Assert.That(shooter.ShipRuntime.TryToggleWeaponSystems(start), Is.True);
            var stats = shooter.ShipRuntime.BaseStats;
            shooter.ShipRuntime.ApplyConfiguration(stats with { EnergyProduction = 1200 + stats.EnergyConsumption },
                shooter.ShipRuntime.InstalledShipConfiguration);
            shooter.ShipRuntime.AdvanceResources(start);
            shooter.ShipRuntime.ApplyConfiguration(stats, shooter.ShipRuntime.InstalledShipConfiguration);
            weapons.EntityIndex = _ => 0;
            var session = Guid.NewGuid();
            weapons.Session = () => session;
            AcceptedShot? accepted = null;
            weapons.Accepted = shot => accepted = shot;
            using var sensors = new ShipSensorController(world);
            sensors.Bind(shooter);
            var point = PickPoint(world, station);
            Assert.That(sensors.IsProtectedAt(point), Is.False);
            sensors.SelectAt(point);
            Assert.That(sensors.IsProtectedAt(point), Is.True);
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, shooter.EquipmentController.Revision)
                { WeaponTarget = -station.Id });
            weapons.Step(start, _ => true);
            Assert.That(accepted.HasValue, Is.False);
            shooter.ShipRuntime.SetAttackPermissions(TargetCategories.Allied);
            weapons.Step(start + 1, _ => true);
            Assert.That(accepted.HasValue, Is.False);
            shooter.ShipRuntime.SetAttackPermissions(TargetCategories.Neutral);
            Assert.That(sensors.IsProtectedAt(point), Is.False);
            weapons.Step(start + 2, _ => true);
            Assert.That(accepted.HasValue, Is.True);
            Assert.That(accepted!.Value.TargetContact, Is.True);
            Assert.That(accepted!.Value.ShieldContact, Is.True);
            Assert.That(station.Runtime.Shield, Is.LessThan(station.Definition.ShieldCapacity));
            Assert.That(station.Runtime.Health, Is.EqualTo(station.Definition.Health));
            Assert.That(body.Position, Is.EqualTo(station.Position));
            var warnings = new List<(int, long)>();
            world.StationCeaseFire += (peer, id) => warnings.Add((peer, id));
            weapons.Step(start + 12, _ => true);
            Assert.That(warnings, Is.Empty);
            weapons.Step(start + 22, _ => true);
            Assert.That(warnings, Is.EqualTo(new[] { (1, station.Id) }));
            Assert.That(shooter.Docking.HasPermission, Is.False);
            Assert.That(shooter.ShipRuntime.TryToggleWeaponSystems(start + 23), Is.True);
            Assert.That(world.RequestLandingPermission(shooter, station.Id, start + 23), Is.EqualTo(StationDockingResult.FineDue));
            sensors.SelectAt(PickPoint(world, station));
            world.DamageSpaceStation(station.Id, 100000, (start + 23) * SimulationTiming.DeltaSeconds);
            sensors.Refresh();
            Assert.That(station.Runtime.Destroyed, Is.True);
            Assert.That(sensors.SelectedTarget, Is.Null);
            Assert.That(world.PickSpaceStation(station.Position), Is.Null);
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }
}
