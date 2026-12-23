using sMPGWM.Scripts.AbilitySystem;
using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Tests.Support;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class WeaponSimulationTests
{
    [Test]
    public void EnergyPublicationIncludesCommittedShotSequence()
    {
        var world = CreateWorld(laser: true);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            ship.EquipmentController.ApplyWeaponGroupDefinition(["weapon_2"], []);
            var item = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_2")]!;
            var sequence = item.WeaponRuntimeState!.Sequence;
            var energy = ship.ShipRuntime.Energy.Current;
            var publications = 0;
            ship.ShipRuntime.Changed += () =>
            {
                publications++;
                Assert.That(item.WeaponRuntimeState.Sequence, Is.EqualTo(sequence + 1));
                Assert.That(ship.ShipRuntime.Energy.Current, Is.LessThan(energy));
            };
            Configure(weapons, _ => { });
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision));
            weapons.Step(1, _ => true);
            Assert.That(publications, Is.EqualTo(1));
            Assert.That(weapons.AcceptedCount, Is.EqualTo(1));
        }
        finally { world.Clear(); world.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void IdleWeaponStepsDoNotAllocateAfterPreparation(bool fullSimulation)
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        using var abilities = new sMPGWM.Scripts.AbilitySystem.AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = new GameplaySimulation(world, abilities);
        try
        {
            Configure(weapons, _ => { });
            Configure(simulation.WeaponSimulation, _ => { });
            Func<int, bool> ready = _ => true;
            Action<int, long, sMPGWM.Scripts.AbilitySystem.AbilityActivationResult> completed = (_, _, _) => { };
            for (var tick = 0; tick < 1000; tick++)
                if (fullSimulation) simulation.Step(tick, ready, completed);
                else weapons.Step(tick, ready);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var tick = 1000; tick < 2000; tick++)
                if (fullSimulation) simulation.Step(tick, ready, completed);
                else weapons.Step(tick, ready);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
            Assert.That(weapons.AcceptedCount, Is.Zero);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void AuthoredHitscanWeaponExecutesWithoutANameWhitelist()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            var equipment = ship.EquipmentController;
            var slot = equipment.FindSlot("weapon_2");
            ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, slot);
            var item = ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, slot, "prototype_laser_mk3");
            equipment.ApplyWeaponGroupDefinition(["weapon_2"], []);
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision));
            weapons.Step(0, _ => true);
            Assert.That(shots.Count, Is.EqualTo(1));
            Assert.That(shots[0].Item, Is.EqualTo(item.Id.Value));
            Assert.That(item.WeaponExecutionPlan, Is.SameAs(WeaponDefinitionCompiler.Prepare(item.ItemDefinition)));
            Assert.That(shots[0].Profile, Is.EqualTo(((WeaponItemDefinition)item.ItemDefinition).Presentation.Index));
        }
        finally { world.Clear(); world.Free(); }
    }

    private static ItemEntity FitUpgradedSecondary(ShipController ship, string weaponId, bool solo = false)
    {
        var equipment = ship.EquipmentController;
        var secondary = equipment.FindSlot("weapon_2");
        var upgrade = equipment.FindSlot("hightech_slot_1");
        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, secondary, upgrade);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, upgrade, "heavy_weapon_upgrade");
        var weapon = ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, secondary, weaponId);
        if (solo) equipment.ApplyWeaponGroupDefinition(["weapon_2"], []);
        else equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);
        ship.ShipRuntime.CommitConfiguration(0);
        return weapon;
    }

    [Test]
    public void PlasmaHitsShieldsImmediatelyAlongsideVulcanAndSpendsEnergyOnMisses()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            target.ShipRuntime.SetFaction(2);
            target.ShipRuntime.SetShieldCurrent(100);
            ship.GlobalPosition = new(10000, 10000);
            var equipment = ship.EquipmentController;
            var plasma = FitUpgradedSecondary(ship, "plasma_mk1");
            var energy = ship.ShipRuntime.Energy.Current;
            var vulcan = ship.ShipWeaponController.GetEffectiveValues(equipment.FindSlot("weapon_1"));
            var origin = ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[0];
            PhysicsServer2D.ShapeSetData(shape, 40f);
            AddBlocker(body, shape, ship, origin + Vector2.Right * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(body, target.GetInstanceId());
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 3, equipment.Revision));
            weapons.Step(0, _ => true);
            Assert.That(world.Projectiles.Count, Is.Zero);
            Assert.That(shots.Count, Is.EqualTo(2));
            Assert.That(shots[0].Origin, Is.EqualTo(origin));
            Assert.That(shots[1].Origin, Is.EqualTo(ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[1]));
            Assert.That(shots[1].Item, Is.EqualTo(plasma.Id.Value));
            Assert.That(shots[1].Profile, Is.EqualTo(GameplayDefinitions.Current.WeaponPresentations.GetById("plasma_standard").Index));
            Assert.That(shots[1].ShieldContact, Is.True);
            var plasmaDefinition = (WeaponItemDefinition)plasma.ItemDefinition;
            var shieldDamage = plasmaDefinition.Damage * plasmaDefinition.ShieldDamageMultiplier;
            Assert.That(target.ShipRuntime.Shield.Current, Is.EqualTo(100 - vulcan.Damage - shieldDamage).Within(1e-8));
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(energy - 5));

            ship.GlobalPosition += Vector2.Down * 1000;
            ship.SetInput(ship.ShipInputState with { FireMask = 2 });
            weapons.Step(15, _ => true);
            Assert.That(shots.Count, Is.EqualTo(3));
            Assert.That(shots[2].Item, Is.EqualTo(plasma.Id.Value));
            Assert.That(shots[2].Hit, Is.False);
            Assert.That(shots[2].TargetContact, Is.False);
            Assert.That(shots[2].Endpoint.DistanceTo(shots[2].Origin), Is.EqualTo(plasma.WeaponExecutionPlan!.Definition.Range).Within(.01));
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(energy - 10));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HitscanIgnoresPickupAndShieldAreasAndUsesLatestPhysicsHullSurface(bool transformedParent)
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        using var query = new sMPGWM.Scripts.CollisionSystem.HitscanQuery();
        Node2D? parent = null;
        if (transformedParent)
        {
            parent = new Node2D { Position = new(600, 800), Rotation = .7f, Scale = new(2, 2) };
            root.AddChild(parent);
        }
        (parent ?? root).AddChild(world);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var pickup = PhysicsServer2D.BodyCreate();
        var area = PhysicsServer2D.AreaCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            target.ShipRuntime.SetFaction(2);
            target.GlobalPosition = ship.GlobalPosition + Vector2.Right * 200;
            target.ForceUpdateTransform();
            PhysicsServer2D.ShapeSetData(shape, 10f);
            // The authored polygon is baked on the next engine frame; install a synchronous test hull.
            PhysicsServer2D.BodySetMode(target.GetRid(), PhysicsServer2D.BodyMode.Static);
            PhysicsServer2D.BodyAddShape(target.GetRid(), shape);
            PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, new Transform2D(0, target.GlobalPosition));
            Assert.That(PhysicsServer2D.BodyGetState(target.GetRid(), PhysicsServer2D.BodyState.Transform).AsTransform2D().Origin,
                Is.EqualTo(target.GlobalPosition), "The synchronous hull must use the node transform.");
            Assert.That(PhysicsServer2D.BodyGetObjectInstanceId(target.GetRid()), Is.EqualTo(target.GetInstanceId()));
            AddBlocker(pickup, shape, ship, ship.GlobalPosition + Vector2.Right * 50);
            PhysicsServer2D.BodySetCollisionLayer(pickup, 1u << 5);
            PhysicsServer2D.AreaAddShape(area, shape);
            PhysicsServer2D.AreaSetCollisionLayer(area, 1u << 6);
            PhysicsServer2D.AreaSetTransform(area, new Transform2D(0, ship.GlobalPosition + Vector2.Right * 100));
            PhysicsServer2D.AreaSetSpace(area, ship.GetWorld2D().Space);
            query.Prepare(world, ship, TargetCategories.Enemy);
            var hit = query.Cast(ship.GlobalPosition, ship.GlobalPosition + Vector2.Right * 500);
            Assert.That(hit.Target, Is.SameAs(target));
            var first = hit.Position;
            target.GlobalPosition += Vector2.Right * 100;
            target.ForceUpdateTransform();
            PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, new Transform2D(0, target.GlobalPosition));
            hit = query.Cast(ship.GlobalPosition, ship.GlobalPosition + Vector2.Right * 500);
            Assert.That(hit.Target, Is.SameAs(target));
            Assert.That(hit.Position.X - first.X, Is.EqualTo(100).Within(.01));
            var origin = ship.GlobalPosition;
            var endpoint = origin + Vector2.Right * 500;
            for (var i = 0; i < 100; i++) query.Cast(origin, endpoint);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) query.Cast(origin, endpoint);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero, "Warmed hits must not allocate result dictionaries.");
            Assert.That(query.Cast(origin, origin + Vector2.Left * 500).Hit, Is.False);
            var inside = query.Cast(target.GlobalPosition, endpoint);
            Assert.That(inside.Target, Is.SameAs(target));
            Assert.That(inside.Normal, Is.EqualTo(Vector2.Left));
            Assert.That(inside.Position, Is.EqualTo(target.GlobalPosition));
            using var pointQuery = new PhysicsRayQueryParameters2D
            {
                CollisionMask = sMPGWM.Scripts.CollisionSystem.CollisionLayers.Hitscan,
                HitFromInside = true, CollideWithAreas = false, CollideWithBodies = true
            };
            foreach (var point in new[] { target.GlobalPosition, origin + Vector2.Up * 1000 })
            {
                pointQuery.From = pointQuery.To = point;
                using var expected = ship.GetWorld2D().DirectSpaceState.IntersectRay(pointQuery);
                var actual = query.Cast(point, point);
                Assert.That(actual.Hit, Is.EqualTo(expected.Count != 0));
                if (actual.Hit) Assert.That(actual.Position, Is.EqualTo(expected["position"].AsVector2()));
            }
            target.ShipRuntime.SetFaction(ship.ShipRuntime.FactionId);
            query.Prepare(world, ship, TargetCategories.Enemy);
            Assert.That(query.Cast(origin, endpoint).Hit, Is.False, "Updated alliances must refresh exclusions.");
            query.Prepare(world, ship, TargetCategories.Allied);
            Assert.That(query.Cast(origin, endpoint).Target, Is.SameAs(target));
            target.ShipRuntime.SetFaction(0);
            query.Prepare(world, ship, TargetCategories.Allied | TargetCategories.Enemy);
            Assert.That(query.Cast(origin, endpoint).Hit, Is.False);
            query.Prepare(world, ship, TargetCategories.Neutral);
            Assert.That(query.Cast(origin, endpoint).Target, Is.SameAs(target));
        }
        finally
        {
            PhysicsServer2D.FreeRid(pickup); PhysicsServer2D.FreeRid(area); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
            parent?.Free();
        }
    }

    [Test]
    public void MixedPhysicalFireResolvesInstantHitAndIndependentDelayedContact()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            target.ShipRuntime.SetFaction(2);
            target.ShipRuntime.SetShieldCurrent(100);
            ship.GlobalPosition = new(10000, 10000);
            var equipment = ship.EquipmentController;
            FitUpgradedSecondary(ship, "hercules_mk1");
            var primary = ship.ShipWeaponController.GetEffectiveValues(equipment.FindSlot("weapon_1"));
            var heading = ship.GlobalTransform.X.Normalized();
            var origin = ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[1];
            // Cover both muzzle paths while keeping the projectile's first contact 90 px ahead.
            PhysicsServer2D.ShapeSetData(shape, 40f);
            AddBlocker(body, shape, ship, origin + heading * 130);
            PhysicsServer2D.BodyAttachObjectInstanceId(body, target.GetInstanceId());
            var shots = new List<AcceptedShot>();
            var flights = new List<ProjectileEvent>();
            Configure(weapons, shots.Add);
            weapons.EntityIndex = id => id == target.EntityId ? 2 : 1;
            weapons.ProjectileChanged = flights.Add;
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 3, equipment.Revision));
            weapons.Step(0, _ => true);
            Assert.That(shots.Count, Is.EqualTo(1));
            Assert.That(shots[0].Origin, Is.EqualTo(ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[0]));
            Assert.That(shots[0].Hit, Is.True);
            Assert.That(target.ShipRuntime.Shield.Current, Is.EqualTo(100 - primary.Damage).Within(1e-8));
            Assert.That(flights.Count, Is.EqualTo(1));
            Assert.That(flights[0].Kind, Is.EqualTo(ProjectileEventKind.Launch));
            Assert.That(flights[0].Origin, Is.EqualTo(origin));
            Assert.That(flights[0].Velocity, Is.EqualTo(heading * 800));
            Assert.That(flights[0].DurationTicks, Is.EqualTo(300));
            Assert.That(world.Projectiles.Active[0].Damage, Is.EqualTo(new Scripts.CombatSystem.DamageRequest(350, .8, 1, 15)));
            ship.ClearInput();
            for (var tick = 1; tick <= 6; tick++) weapons.Step(tick, _ => true);
            Assert.That(target.ShipRuntime.IsAlive, Is.True);
            Assert.That(flights.Count, Is.EqualTo(1));
            weapons.Step(7, _ => true);
            Assert.That(target.ShipRuntime.IsAlive, Is.False);
            Assert.That(flights.Count, Is.EqualTo(2));
            Assert.That(flights[1].Kind, Is.EqualTo(ProjectileEventKind.Impact));
            Assert.That(flights[1].TargetContact, Is.True);
            Assert.That(flights[1].Position.DistanceTo(origin + heading * 90), Is.LessThan(.01));
            Assert.That(flights[1].ShieldContact, Is.True);
            var contact = target.ToLocal(flights[1].Position);
            Assert.That(flights[1].ShieldImpact, Is.EqualTo(new ShieldImpact(2, contact)
                { Revision = target.ShipRuntime.Revision }));
            var state = new ShipGameplaySyncState();
            target.CaptureGameplaySyncState(state);
            Assert.That(state.LatestShieldContact, Is.EqualTo(new ShieldContact(state.Revision, contact)));
            Assert.That(world.Projectiles.Count, Is.Zero);
            weapons.Step(60, _ => true);
            Assert.That(flights.Count, Is.EqualTo(2));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void ThinMovingTargetUsesDefensesAtImpactAndModifiersAtLaunchAfterShooterLeaves()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            target.ShipRuntime.SetFaction(2);
            ship.GlobalPosition = new(10000, 10000);
            var source = new StatContributionSource(StatContributionKind.Player, 1);
            ship.ShipRuntime.SetStatModifiers(source,
                [new(ShipStat.WeaponDamage, StatModifierOperation.Flat, -250),
                 new(ShipStat.WeaponShieldDamage, StatModifierOperation.Flat, 5),
                 new(ShipStat.WeaponArmorPenetration, StatModifierOperation.Flat, 5)]);
            Configure(weapons, _ => Assert.Fail("Projectile was treated as hitscan."));
            FireHeavy(ship);
            weapons.Step(0, _ => true);
            var flight = world.Projectiles.Active[0];
            Assert.That(flight.Damage.Damage, Is.EqualTo(100));
            Assert.That(flight.Damage.ShieldDamageMultiplier, Is.EqualTo(.85).Within(1e-12));
            Assert.That(flight.Damage.ArmorPenetrationPercent, Is.EqualTo(20));
            ship.ShipRuntime.RemoveStatModifiers(source);
            world.Despawn(1);
            weapons.Step(7, _ => true);
            target.ShipRuntime.SetShieldCurrent(42.5);
            var before = target.ShipRuntime.Health.Current;
            var expected = 50 * 100 / (100 + target.ShipRuntime.ResolvedShipStats.Armor * .8);
            PhysicsServer2D.ShapeSetData(shape, 1f);
            AddBlocker(body, shape, target, flight.Origin + flight.Velocity.Normalized() * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(body, target.GetInstanceId());
            weapons.Step(8, _ => true);
            Assert.That(world.Projectiles.Count, Is.Zero);
            Assert.That(target.ShipRuntime.Shield.Current, Is.Zero);
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(before - expected).Within(1e-8));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void HeavyReloadOverlapsCooldownAndMissExpiresAtLifetimeBeforePoolReuse()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            var events = new List<ProjectileEvent>();
            Configure(weapons, _ => Assert.Fail());
            weapons.ProjectileChanged = events.Add;
            FireHeavy(ship);
            var item = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_2")]!;
            for (var tick = 0; tick <= 300; tick++)
            {
                weapons.MaintainReloads(tick);
                weapons.Step(tick, _ => true);
                if (tick == 30) Assert.That(item.WeaponRuntimeState!.Rounds, Is.EqualTo(1));
            }
            Assert.That(events.Count, Is.EqualTo(7));
            Assert.That(events[1].Kind, Is.EqualTo(ProjectileEventKind.Launch));
            Assert.That(events[1].Tick, Is.EqualTo(60));
            Assert.That(events[1].Sequence, Is.EqualTo(2));
            Assert.That(events[1].Muzzle, Is.EqualTo(1));
            Assert.That(events[5].Kind, Is.EqualTo(ProjectileEventKind.Expire));
            Assert.That(events[5].Tick, Is.EqualTo(300));
            Assert.That(events[5].Sequence, Is.EqualTo(events[0].Sequence));
            Assert.That(events[5].Position.DistanceTo(events[0].Origin), Is.EqualTo(4000).Within(.01));
            Assert.That(events[6].Kind, Is.EqualTo(ProjectileEventKind.Launch));
            Assert.That(world.Projectiles.HighWater, Is.EqualTo(5));
            Assert.That(world.Projectiles.Active[0].LaunchTick, Is.EqualTo(60));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void ActiveFlightRestoresWithNewSessionWithoutReplayingLaunch()
    {
        var world = CreateWorld();
        var restored = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(restored);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        using var resumedAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var resumed = new WeaponSimulation(restored, resumedAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            Configure(weapons, _ => Assert.Fail());
            Configure(resumed, _ => Assert.Fail());
            FireHeavy(ship);
            weapons.Step(0, _ => true);
            weapons.Step(10, _ => true);
            var state = world.CaptureState(10, 0);
            var events = new List<ProjectileEvent>();
            resumed.ProjectileChanged = events.Add;
            restored.RestoreState(state);
            resumed.VisitProjectiles(events.Add);
            Assert.That(events.Count, Is.EqualTo(1));
            Assert.That(events[0].Kind, Is.EqualTo(ProjectileEventKind.Baseline));
            Assert.That(events[0].Session, Is.EqualTo(resumed.Session!()));
            Assert.That(events[0].Tick, Is.Zero);
            Assert.That(restored.Projectiles.Active[0], Is.EqualTo(world.Projectiles.Active[0]));
            resumed.Step(299, _ => true);
            Assert.That(events.Count, Is.EqualTo(1));
            resumed.Step(300, _ => true);
            Assert.That(events[1].Kind, Is.EqualTo(ProjectileEventKind.Expire));
            Assert.That(restored.Projectiles.Count, Is.Zero);
            Assert.That(world.Projectiles.Count, Is.EqualTo(1));
            var flight = state.Projectiles[0];
            Assert.Throws<ArgumentException>(() => new RestoredWorldState(300, 0, 0, [], [], projectiles: [flight]));
            Assert.Throws<ArgumentException>(() => new RestoredWorldState(10, 0, 0, [], [],
                projectiles: [flight with { Velocity = flight.Velocity * 2 }]));
            Assert.Throws<ArgumentException>(() => new RestoredWorldState(10, 0, 0, [], [],
                projectiles: [flight with { Target = new(ship.EntityId, 5, 0) }]));
        }
        finally { restored.Clear(); restored.Free(); world.Clear(); world.Free(); }
    }

    [Test]
    public void FractionalProjectileLifetimeClipsTheLastSegmentBeforeCollision()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            var ship = world.Players[1].ControlledShip!;
            var weapon = (WeaponItemDefinition)GameplayDefinitions.Current.Items.GetById("hercules_mk1");
            var shortLived = weapon with { Projectile = weapon.Projectile! with { Flight = weapon.Projectile.Flight with { MaxLifetimeMs = 25 } } };
            var plan = WeaponDefinitionCompiler.Prepare(shortLived)!;
            Assert.That(plan.FlightDurationTicks, Is.EqualTo(1.5));
            var origin = new Vector2(10000, 10000);
            PhysicsServer2D.ShapeSetData(shape, 1f);
            AddBlocker(body, shape, ship, origin + Vector2.Right * 24);
            world.Projectiles.Restore([new ProjectileFlight(ship.EntityId, 1, 0, 1, 1, 0, plan.Profile, 0,
                origin, Vector2.Right * plan.ProjectileSpeed, plan.FlightDurationTicks, new(1, 1, 1, 0), weapon.Targets, weapon.AffectedTargets)], 0);
            var events = new List<ProjectileEvent>();
            Configure(weapons, _ => Assert.Fail());
            weapons.ProjectileChanged = events.Add;
            weapons.Step(1, _ => true);
            Assert.That(world.Projectiles.Count, Is.EqualTo(1));
            weapons.Step(2, _ => true);
            Assert.That(events, Has.Count.EqualTo(1));
            Assert.That(events[0].Kind, Is.EqualTo(ProjectileEventKind.Expire));
            Assert.That(events[0].Position, Is.EqualTo(origin + Vector2.Right * 20));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void FullPoolPreservesSupplyAndCadenceUntilCapacityReturns()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            FireHeavy(ship);
            Configure(weapons, _ => Assert.Fail());
            var state = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_2")]!.WeaponRuntimeState!;
            var profile = GameplayDefinitions.Current.WeaponPresentations.GetById("heavy_canon_standard").Index;
            var flights = new ProjectileFlight[ProjectilePool.Capacity];
            for (var i = 0; i < flights.Length; i++)
                flights[i] = new(ship.EntityId, 1, 0, 1, i + 1, 0, profile, 0, ship.GlobalPosition, Vector2.Right * 800, 2, new(1, 1, 1, 0),
                    TargetCategories.Enemy, TargetCategories.None);
            world.Projectiles.Restore(flights, 0);
            weapons.Step(1, _ => true);
            Assert.That(world.Projectiles.Rejected, Is.EqualTo(1));
            Assert.That(state.Sequence, Is.Zero);
            Assert.That(state.Rounds, Is.EqualTo(1));
            weapons.Step(2, _ => true);
            Assert.That(state.Sequence, Is.EqualTo(1));
            Assert.That(state.Rounds, Is.Zero);
            Assert.That(world.Projectiles.Count, Is.EqualTo(1));
        }
        finally { world.Clear(); world.Free(); }
    }

    private static WeaponRuntimeState FireRocket(ShipController ship, long selection, bool hazardous = false)
    {
        var item = FitUpgradedSecondary(ship, hazardous ? "hazardous_rocket_launcher_mk1" : "rocket_launcher_mk1", solo: true);
        ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision) { WeaponTarget = selection });
        return item.WeaponRuntimeState!;
    }

    [TestCase(0, TargetCategories.Neutral, true)]
    [TestCase(0, TargetCategories.Neutral, false)]
    [TestCase(1, TargetCategories.Allied, true)]
    [TestCase(1, TargetCategories.Allied, false)]
    public void RocketChecksPermissionsAtClickLaunchAndImpact(int faction, TargetCategories permission, bool protectInFlight)
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, abilities);
        using var sensors = new ShipSensorController(world);
        var shape = PhysicsServer2D.CircleShapeCreate();
        var blocker = PhysicsServer2D.BodyCreate();
        try
        {
            world.BindLocalPeer(1);
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            ship.Teleport(new(10000, 10000), 0, Vector2.Zero);
            var origin = ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[0];
            target.Teleport(origin + Vector2.Right * 200, 0, Vector2.Zero);
            target.ShipRuntime.SetFaction(faction);
            target.ShipRuntime.SetShieldCurrent(100);
            sensors.Bind(ship);
            PhysicsServer2D.ShapeSetData(shape, 20f);
            PhysicsServer2D.BodySetMode(target.GetRid(), PhysicsServer2D.BodyMode.Static);
            PhysicsServer2D.BodyAddShape(target.GetRid(), shape);
            PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, target.GlobalTransform);
            AddBlocker(blocker, shape, ship, target.GlobalPosition + Vector2.Right * 80);
            Configure(weapons, _ => Assert.Fail());
            weapons.ResolveEntity = _ => target.EntityId;
            var magazine = FireRocket(ship, 2, hazardous: true);
            ship.ShipRuntime.SetAttackPermissions(permission == TargetCategories.Allied ? TargetCategories.Neutral : TargetCategories.Allied);
            Assert.That(sensors.IsProtectedAt(target.DisplayedPosition), Is.True);
            weapons.Step(0, _ => true);
            Assert.That(weapons.AcceptedCount, Is.Zero);
            Assert.That(magazine.Rounds, Is.EqualTo(magazine.Capacity));
            ship.ShipRuntime.SetAttackPermissions(permission);
            Assert.That(sensors.IsProtectedAt(target.DisplayedPosition), Is.False);
            weapons.Step(1, _ => true);
            Assert.That(world.Projectiles.Active[0].Target.ShipId, Is.EqualTo(target.EntityId));
            ship.ClearInput();
            if (protectInFlight) ship.ShipRuntime.SetAttackPermissions(TargetCategories.None);
            Assert.That(ship.ShipRuntime.TryToggleWeaponSystems(2), Is.True);
            ProjectileEvent impact = default;
            weapons.ProjectileChanged = value => impact = value;
            for (var tick = 2; tick < 30; tick++) weapons.Step(tick, _ => true);
            Assert.That(impact.Kind, Is.EqualTo(ProjectileEventKind.Impact));
            Assert.That(impact.ShieldContact, Is.EqualTo(!protectInFlight));
            if (protectInFlight) Assert.That(impact.Position.X - origin.X, Is.EqualTo(260).Within(1));
            else Assert.That(impact.Position.X, Is.LessThan(target.GlobalPosition.X));
            Assert.That(target.ShipRuntime.Shield.Current, Is.EqualTo(protectInFlight ? 100 : 28).Within(.001));
            if (protectInFlight) Assert.That(target.ShipRuntime.ActiveBehaviours, Is.Empty);
        }
        finally
        {
            PhysicsServer2D.FreeRid(blocker);
            PhysicsServer2D.FreeRid(shape);
            world.Clear();
            world.Free();
        }
    }

    [Test]
    public void UnguidedRocketFliesStraightThroughReloadAndExpiresWithoutBlast()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            var origin = ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[0];
            target.ShipRuntime.SetFaction(2);
            target.GlobalPosition = origin + new Vector2(1200, 80);
            target.ShipRuntime.SetShieldCurrent(100);
            var shield = target.ShipRuntime.Shield.Current;
            var events = new List<ProjectileEvent>();
            Configure(weapons, _ => Assert.Fail());
            weapons.ResolveEntity = _ => target.EntityId;
            weapons.ProjectileChanged = value => { if (value.Kind != ProjectileEventKind.Correction) events.Add(value); };
            var state = FireRocket(ship, 0);
            for (var tick = 0; tick <= 120; tick++)
            {
                weapons.MaintainReloads(tick);
                weapons.Step(tick, _ => true);
                if (tick == 0)
                {
                    Assert.That(state.Rounds, Is.Zero);
                    Assert.That(state.ReloadDeadlineTick, Is.EqualTo(120));
                    ship.SetInput(ship.ShipInputState with { WeaponTarget = 2 });
                }
            }
            Assert.That(events, Has.Count.EqualTo(2));
            Assert.That(events[0].Velocity, Is.EqualTo(Vector2.Right * 750));
            Assert.That(events[0].DurationTicks, Is.EqualTo(180));
            Assert.That(events[1].Kind, Is.EqualTo(ProjectileEventKind.Launch));
            Assert.That(events[1].Tick, Is.EqualTo(120));
            Assert.That(world.Projectiles.Active[0].Target, Is.EqualTo(default(ProjectileTarget)));
            Assert.That(world.Projectiles.Active[1].Target.ShipId, Is.EqualTo(target.EntityId));
            ship.ClearInput();
            target.GlobalPosition = origin + new Vector2(2250, 80);
            for (var tick = 121; tick <= 180; tick++) weapons.Step(tick, _ => true);
            Assert.That(events, Has.Count.EqualTo(3));
            Assert.That(events[2].Kind, Is.EqualTo(ProjectileEventKind.Expire));
            Assert.That(events[2].Sequence, Is.EqualTo(events[0].Sequence));
            Assert.That(events[2].Tick, Is.EqualTo(180));
            Assert.That(events[2].Position, Is.EqualTo(origin + Vector2.Right * 2250));
            Assert.That(target.ShipRuntime.Shield.Current, Is.EqualTo(shield));
            Assert.That(world.Projectiles.Count, Is.EqualTo(1));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void GuidedRocketTurnsTowardItsOriginalTargetAndRestoresMidTurn()
    {
        var world = CreateWorld();
        var restored = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(restored);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        using var resumedAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var resumed = new WeaponSimulation(restored, resumedAbilities);
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            target.ShipRuntime.SetFaction(2);
            target.GlobalPosition = ship.GlobalPosition + new Vector2(550, 300);
            Configure(weapons, _ => Assert.Fail());
            Configure(resumed, _ => Assert.Fail());
            weapons.ResolveEntity = id => id == 2 ? target.EntityId : null;
            var events = new List<ProjectileEvent>();
            weapons.ProjectileChanged = events.Add;
            FireRocket(ship, 2);
            weapons.Step(0, _ => true);
            ship.ClearInput();
            for (var tick = 1; tick <= 8; tick++) weapons.Step(tick, _ => true);
            var flight = world.Projectiles.Active[0];
            Assert.That(flight.Velocity.Length(), Is.EqualTo(750).Within(.01));
            Assert.That(Mathf.RadToDeg(flight.Velocity.Angle()), Is.EqualTo(12).Within(.01));
            Assert.That(events, Has.Count.EqualTo(3));
            Assert.That(events[2].Kind, Is.EqualTo(ProjectileEventKind.Correction));
            Assert.That(events[2].Origin, Is.EqualTo(flight.PositionAt(8)));
            Assert.That(events[2].DurationTicks, Is.EqualTo(172));
            restored.RestoreState(world.CaptureState(8, 0));
            resumed.VisitProjectiles(events.Add);
            Assert.That(events[3].Kind, Is.EqualTo(ProjectileEventKind.Baseline));
            Assert.That(events[3].Velocity, Is.EqualTo(flight.Velocity));
            Assert.That(events[3].Origin, Is.EqualTo(flight.PositionAt(8)));
            Assert.That(events[3].Tick, Is.EqualTo(8));
            Assert.That(events[3].DurationTicks, Is.EqualTo(172));
            resumed.Step(9, _ => true);
            weapons.Step(9, _ => true);
            Assert.That(restored.Projectiles.Active[0], Is.EqualTo(world.Projectiles.Active[0]));
        }
        finally { restored.Clear(); restored.Free(); world.Clear(); world.Free(); }
    }

    [Test]
    public void SharpLateralBoostCanBreakLockPermanently()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            var origin = ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[0];
            target.GlobalPosition = origin + Vector2.Right * 300;
            target.ShipRuntime.SetFaction(2);
            Configure(weapons, _ => Assert.Fail());
            weapons.ResolveEntity = _ => target.EntityId;
            FireRocket(ship, 2);
            weapons.Step(0, _ => true);
            ship.ClearInput();
            for (var tick = 1; tick <= 40; tick++)
            {
                if (tick > 8) target.GlobalPosition += Vector2.Down * (625f / 60);
                weapons.Step(tick, _ => true);
            }
            var flight = world.Projectiles.Active[0];
            Assert.That(flight.Target, Is.EqualTo(default(ProjectileTarget)));
            Assert.That(flight.Velocity.Y, Is.GreaterThan(0));
            target.GlobalPosition = flight.PositionAt(40) + flight.Velocity.Rotated(.2f) * .5f;
            weapons.Step(41, _ => true);
            Assert.That(world.Projectiles.Active[0].Velocity, Is.EqualTo(flight.Velocity));
        }
        finally { world.Clear(); world.Free(); }
    }

    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(true, false)]
    [TestCase(false, false)]
    public void RocketImpactAppliesOneBlastAtContactEvenOnWorldGeometry(bool directShip, bool hazardous)
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            world.ApproveSpawn(3, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            var nearby = world.Players[3].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            var origin = ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[0];
            target.GlobalPosition = origin + new Vector2(1300, 140);
            nearby.GlobalPosition = target.GlobalPosition + Vector2.Down * 65;
            foreach (var victim in new[] { target, nearby })
            {
                victim.ShipRuntime.SetFaction(2);
                victim.ShipRuntime.SetShieldCurrent(100);
            }
            PhysicsServer2D.ShapeSetData(shape, 15f);
            AddBlocker(body, shape, ship, target.GlobalPosition);
            if (directShip) PhysicsServer2D.BodyAttachObjectInstanceId(body, target.GetInstanceId());
            var events = new List<ProjectileEvent>();
            Configure(weapons, _ => Assert.Fail());
            weapons.ProjectileChanged = events.Add;
            weapons.ResolveEntity = _ => target.EntityId;
            ship.ShipRuntime.SetStatModifiers(new(StatContributionKind.Player, 1),
                [new(ShipStat.WeaponArmorPenetration, StatModifierOperation.Flat, 25)]);
            FireRocket(ship, 2, hazardous);
            weapons.Step(0, _ => true);
            Assert.That(world.Projectiles.Active[0].Damage.ArmorPenetrationPercent, Is.Zero);
            ship.ClearInput();
            for (var tick = 1; tick <= 180; tick++) weapons.Step(tick, _ => true);
            Assert.That(events[^1].Kind, Is.EqualTo(ProjectileEventKind.Impact));
            Assert.That(events[^1].Position.DistanceTo(target.GlobalPosition), Is.EqualTo(15).Within(.1));
            Assert.That(events[^1].TargetContact, Is.EqualTo(directShip));
            Assert.That(events[^1].ShieldContact, Is.EqualTo(directShip));
            Assert.That(target.ShipRuntime.Shield.Current, Is.EqualTo(hazardous ? 28 : 4).Within(1e-8));
            Assert.That(nearby.ShipRuntime.Shield.Current, Is.EqualTo(hazardous ? 28 : 4).Within(1e-8));
            foreach (var victim in new[] { target, nearby })
            {
                Assert.That(victim.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(hazardous ? 1 : 0));
                if (hazardous)
                    Assert.That(victim.ShipRuntime.ActiveBehaviours[0].DefinitionId, Is.EqualTo("infection"));
            }
            Assert.That(world.Projectiles.Count, Is.Zero);
        }
        finally
        {
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [TestCase(3, false, false, 1)]
    [TestCase(3, false, false, 2)]
    [TestCase(101, false, false, 1)]
    [TestCase(3, true, false, 1)]
    [TestCase(3, false, true, 1)]
    [TestCase(0, false, true, 1)]
    public void PaidBlastChecksOnceForAllSurvivorsAndChargesOnlyTheOriginalShip(int cost, bool immune, bool replaced, int rockets)
    {
        var world = CreateWorld();
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, abilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            var shooter = world.Players[1].ControlledShip!;
            shooter.GlobalPosition = new(10000, 10000);
            var origin = shooter.GlobalTransform * shooter.ShipRuntime.WeaponFixturePoints[0];
            var point = origin + Vector2.Right * 900;
            var victims = new ShipController[3];
            for (var index = 0; index < victims.Length; index++)
            {
                world.ApproveSpawn(index + 2, PlayerStartupData.Create());
                var victim = world.Players[index + 2].ControlledShip!;
                victims[index] = victim;
                victim.GlobalPosition = point + Vector2.Down * (60 + 10 * index);
                victim.ShipRuntime.SetFaction(2);
                victim.ShipRuntime.SetShieldCurrent(100);
                if (immune) victim.ShipRuntime.SetCondition(GameplayDefinitions.Current.Conditions.GetById("infectionImmune"), true);
            }
            world.ApproveSpawn(5, PlayerStartupData.Create());
            var ally = world.Players[5].ControlledShip!;
            ally.GlobalPosition = point + Vector2.Up * 60;
            var allyShield = ally.ShipRuntime.Shield.Current;
            PhysicsServer2D.ShapeSetData(shape, 15f);
            AddBlocker(body, shape, shooter, point);
            Configure(weapons, _ => Assert.Fail());
            FireRocket(shooter, 0, true);
            weapons.Step(0, _ => true);
            shooter.ClearInput();
            var charge = shooter.ShipRuntime.Energy.Current;
            var flight = world.Projectiles.Active[0];
            var entry = new AbilitySourceEntry("infection", 30000,
                cost == 0 ? [] : [new AbilityCost("energy_storage", cost)]);
            flight = flight with
            {
                ShooterInstanceId = replaced ? Guid.NewGuid() : flight.ShooterInstanceId,
                Definition = flight.Definition! with { Abilities = [entry] }
            };
            world.Projectiles.Restore(rockets == 1 ? [flight] : [flight, flight with { Sequence = 2 }], 0);
            for (var tick = 1; tick <= 180; tick++) weapons.Step(tick, _ => true);
            var accepted = !immune && (cost == 0 || !replaced && charge >= cost);
            Assert.That(shooter.ShipRuntime.Energy.Current, Is.EqualTo(accepted ? charge - cost * rockets : charge));
            Assert.That(shooter.ShipRuntime.AbilityCooldowns, Is.Empty);
            Assert.That(ally.ShipRuntime.ActiveBehaviours, Is.Empty);
            Assert.That(ally.ShipRuntime.Shield.Current, Is.EqualTo(allyShield));
            foreach (var victim in victims)
            {
                Assert.That(victim.ShipRuntime.Shield.Current, Is.EqualTo(rockets == 1 ? 28 : 0).Within(1e-8));
                Assert.That(victim.ShipRuntime.ActiveBehaviours, Has.Count.EqualTo(accepted ? rockets : 0));
            }
        }
        finally
        {
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void ProjectileAbilityRestoresWithoutReplayingLaunchOrApplyingDamage()
    {
        var world = CreateWorld();
        var restored = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(restored);
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        using var weapons = new WeaponSimulation(world, abilities);
        using var resumedAbilities = new AbilityRuntime(data);
        using var resumed = new WeaponSimulation(restored, resumedAbilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var shooter = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            target.ShipRuntime.SetFaction(2);
            shooter.GlobalPosition = new(10000, 10000);
            target.GlobalPosition = shooter.GlobalPosition + Vector2.Right * 400;
            var shield = target.ShipRuntime.Shield.Current;
            var events = new List<ProjectileEvent>();
            Configure(weapons, _ => Assert.Fail());
            Configure(resumed, _ => Assert.Fail());
            weapons.EntityIndex = resumed.EntityIndex = _ => 1;
            weapons.ProjectileChanged = resumed.ProjectileChanged = events.Add;
            var launch = new LaunchProjectileEffect("launch", "Launch", "", "hazardous_rocket", "rocket_standard");
            const TargetCategories direct = TargetCategories.Enemy | TargetCategories.Self;
            const TargetCategories collateral = TargetCategories.Enemy | TargetCategories.Neutral;
            world.Projectiles.LaunchAbility(world, shooter, target, launch, abilities.NextIdentity(), 1, data, direct, collateral);
            weapons.Step(1, _ => true);
            Assert.That(events, Has.Count.EqualTo(1));
            Assert.That(events[0].Kind, Is.EqualTo(ProjectileEventKind.Launch));
            Assert.That(events[0].IsAbility, Is.True);
            Assert.That(events[0].Velocity, Is.EqualTo(Vector2.Right * 750));
            Assert.That(events[0].DurationTicks, Is.EqualTo(180));
            Assert.That(events[0].Profile, Is.EqualTo(data.WeaponPresentations.GetById("rocket_standard").Index));
            var state = world.CaptureState(1, abilities.CaptureSequence());
            restored.RestoreState(state);
            Assert.That(restored.Projectiles.Active[0].Targets, Is.EqualTo(direct));
            Assert.That(restored.Projectiles.Active[0].AffectedTargets, Is.EqualTo(collateral));
            resumedAbilities.RestoreSequence(state.AbilitySequence);
            resumed.VisitProjectiles(events.Add);
            Assert.That(events[1].Kind, Is.EqualTo(ProjectileEventKind.Baseline));
            var victim = restored.Entities[target.EntityId];
            PhysicsServer2D.ShapeSetData(shape, 10f);
            AddBlocker(body, shape, restored.Entities[shooter.EntityId], victim.GlobalPosition - Vector2.Right * 80);
            for (var tick = 2; tick <= 40; tick++) resumed.Step(tick, _ => true);
            Assert.That(events, Has.Count.EqualTo(3));
            Assert.That(events[2].Kind, Is.EqualTo(ProjectileEventKind.Impact));
            Assert.That(victim.ShipRuntime.Conditions, Does.Contain("infected"));
            Assert.That(victim.ShipRuntime.Shield.Current, Is.EqualTo(shield));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            restored.Clear(); restored.Free();
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void TenShipCombatReplicatesOverlappingCloudsAndStackedInfectionToLateJoiners()
    {
        var world = CreateWorld();
        var data = GameplayDefinitions.Current;
        using var abilities = new AbilityRuntime(data);
        using var simulation = new GameplaySimulation(world, abilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        var publishers = new GameplayDeltaState[10];
        var ships = new ShipController[10];
        try
        {
            var origin = new Vector2(10000, 10000);
            var centre = origin + Vector2.Right * 600;
            for (var i = 0; i < ships.Length; i++)
            {
                if (i > 0) world.ApproveSpawn(i + 1, PlayerStartupData.Create());
                var ship = ships[i] = world.Players[i + 1].ControlledShip!;
                publishers[i] = new();
                ship.CollisionLayer = ship.CollisionMask = 0;
                if (i < 2)
                {
                    ship.GlobalPosition = origin + Vector2.Down * (8 * i);
                    FireRocket(ship, 0, true);
                    continue;
                }
                ship.GlobalPosition = centre + Vector2.Down * ((i - 5) * 12);
                ship.ShipRuntime.SetFaction(2);
                ship.ShipRuntime.SetStatModifiers(new(StatContributionKind.Player, i),
                    [new(ShipStat.HealthCapacity, StatModifierOperation.Flat, 5000)]);
                ship.ShipRuntime.SetHealthCurrent(5000);
            }
            // Both alternating muzzle positions must cross the obstruction.
            PhysicsServer2D.ShapeSetData(shape, 45f);
            AddBlocker(body, shape, ships[0], centre);
            var cloud = (CreateAreaEffect)data.Effects.GetById("psionic_drain");
            var session = Guid.NewGuid();
            int Index(string id) => world.Entities[id].ControllingPlayer!.ControllingPeerId;
            var weapons = simulation.WeaponSimulation;
            var impacts = 0;
            weapons.Session = () => session;
            weapons.EntityIndex = Index;
            weapons.ProjectileChanged = value => { if (value.Kind == ProjectileEventKind.Impact) impacts++; };
            var rows = 0;
            void Run(int tick)
            {
                if (tick % 240 == 0)
                    for (var i = 0; i < 2; i++)
                        world.CreateArea(cloud, centre + Vector2.Down * (i * 50), ships[i], abilities.NextIdentity(), tick, data, TargetCategories.Enemy);
                simulation.Step(tick, _ => true, (_, _, _) => { });
                if (tick % 2 != 0) return;
                for (var i = 0; i < ships.Length; i++)
                    if (publishers[i].Encode(i + 1, ships[i].ShipRuntime.CaptureForSync()) != null) rows++;
            }
            for (var tick = 0; tick < 240; tick++) Run(tick);
            impacts = rows = 0;
            for (var tick = 240; tick <= 366; tick++) Run(tick);
            VerifyLateJoin(world, weapons, ships, session, 366, Index);
            for (var tick = 367; tick < 600; tick++) Run(tick);
            Assert.That(impacts, Is.EqualTo(6));
            Assert.That(rows, Is.Positive);
            Assert.That(world.Projectiles.Rejected, Is.Zero);
        }
        finally
        {
            foreach (var publisher in publishers) publisher?.Dispose();
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    private static void VerifyLateJoin(GameWorld world, WeaponSimulation weapons, ShipController[] ships,
        Guid session, long tick, Func<string, int> index)
    {
        var data = GameplayDefinitions.Current;
        using var snapshot = new Godot.Collections.Array();
        foreach (var ship in ships)
        {
            using var row = GameplaySnapshotCodec.Encode(ship.EntityId, ship.ShipRuntime.CaptureForSync());
            snapshot.Add(row);
        }
        var valid = GameplaySnapshotCodec.TryDecode(snapshot, data, out var decoded);
        var areas = new TemporaryArea[world.Areas.Count];
        var packet = new byte[AreaSnapshotCodec.HeaderBytes + areas.Length * AreaSnapshotCodec.RowBytes];
        AreaSnapshotCodec.EncodeInto(session, tick, world.AreaRevision,
            System.Runtime.InteropServices.CollectionsMarshal.AsSpan(world.Areas), [], data, index, packet);
        valid &= AreaSnapshotCodec.TryDecode(packet, session, -1, 0, data, id => ships[id - 1].EntityId,
            areas, [], out _, out _, out var areaCount, out _);
        var flights = new ProjectileEvent[world.Projectiles.Count];
        var offset = 0;
        weapons.VisitProjectiles(value => flights[offset++] = value);
        var profileCount = data.WeaponPresentations.All.Count;
        packet = new byte[ProjectileEventCodec.HeaderBytes + flights.Length * ProjectileEventCodec.FlightBytes];
        ProjectileEventCodec.EncodeInto(session, tick, flights, packet, profileCount);
        valid &= ProjectileEventCodec.TryDecode(packet, flights, profileCount, out _, out _, out var flightCount);
        Assert.That(valid, Is.True);
        Assert.That(flightCount, Is.EqualTo(2));
        Assert.That(areaCount, Is.EqualTo(2));
        Assert.That(decoded, Has.Length.EqualTo(10));
        for (var i = 2; i < decoded.Length; i++)
        {
            var stacks = 0;
            foreach (var status in decoded[i].Behaviours)
                if (status.DefinitionId == "infection") stacks++;
            Assert.That(stacks, Is.GreaterThanOrEqualTo(2));
        }
    }

    [Test]
    public void TenSimultaneousGuidedLaunchesReuseFlightAndCorrectionStorage()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var origin = new Vector2(10000, 10000);
            var target = world.SpawnEntity(new(Guid.NewGuid().ToString("N"), "fighter",
                origin + new Vector2(1300, 400), 0, Vector2.Zero));
            target.ShipRuntime.SetFaction(2);
            target.CollisionLayer = 0;
            for (var peer = 1; peer <= 10; peer++)
            {
                if (peer > 1) world.ApproveSpawn(peer, PlayerStartupData.Create());
                var ship = world.Players[peer].ControlledShip!;
                ship.GlobalPosition = origin + Vector2.Down * (peer * 10);
                FireRocket(ship, 11);
            }
            Configure(weapons, _ => Assert.Fail());
            weapons.ResolveEntity = _ => target.EntityId;
            var corrections = 0;
            weapons.ProjectileChanged = value => { if (value.Kind == ProjectileEventKind.Correction) corrections++; };
            Func<int, bool> ready = _ => true;
            void Run(int tick)
            {
                target.GlobalPosition += Vector2.Down * (tick % 120 < 60 ? 2 : -2);
                weapons.MaintainReloads(tick);
                weapons.Step(tick, ready);
            }
            for (var tick = 0; tick < 240; tick++) Run(tick);
            corrections = 0;
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var tick = 240; tick < 600; tick++) Run(tick);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
            Assert.That(world.Projectiles.HighWater, Is.EqualTo(20));
            Assert.That(world.Projectiles.Rejected, Is.Zero);
            Assert.That(weapons.AcceptedCount, Is.EqualTo(50));
            Assert.That(corrections, Is.GreaterThan(0));
        }
        finally { world.Clear(); world.Free(); }
    }

    private static void FireHeavy(ShipController ship)
    {
        FitUpgradedSecondary(ship, "hercules_mk1", solo: true);
        ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision));
    }

    [TestCase(5)]
    [TestCase(10)]
    public void UpgradedHeavyFlightsReuseTheHostPoolWithoutSteadyAllocations(int players)
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            for (var peer = 1; peer <= players; peer++)
            {
                world.ApproveSpawn(peer, PlayerStartupData.Create());
                var ship = world.Players[peer].ControlledShip!;
                ship.GlobalPosition = new(10000, 10000 + peer * 500);
                var equipment = ship.EquipmentController;
                ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, equipment.FindSlot("weapon_1"));
                FitUpgradedSecondary(ship, "hercules_mk3", solo: true);
                ship.ShipRuntime.SetStatModifiers(new(StatContributionKind.Player, peer),
                    [new(ShipStat.WeaponAttackSpeed, StatModifierOperation.Flat, 1)]);
                ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, equipment.Revision));
            }
            Func<int, bool> ready = _ => true;
            Configure(weapons, _ => Assert.Fail());
            var expired = 0;
            weapons.ProjectileChanged = value => { if (value.Kind == ProjectileEventKind.Expire) expired++; };
            void Run(int tick)
            {
                weapons.MaintainReloads(tick);
                weapons.Step(tick, ready);
            }
            for (var tick = 0; tick < 330; tick++) Run(tick);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var tick = 330; tick < 630; tick++) Run(tick);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(world.Projectiles.HighWater, Is.EqualTo(players * 10));
            Assert.That(world.Projectiles.Rejected, Is.Zero);
            Assert.That(weapons.AcceptedCount, Is.EqualTo(players * 21));
            Assert.That(expired, Is.EqualTo(players * 11));
            Assert.That(allocated, Is.Zero);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void PlayableDefinitionsRejectUnsupportedProfilesAndCadenceBeforeActivation()
    {
        var weapon = (WeaponItemDefinition)GameplayDefinitions.Current.Items.GetById("vulcan_mk1");
        var invalid = weapon with { Presentation = weapon.Presentation with { Index = 256 } };
        Assert.Throws<ArgumentException>(() => ShipWeaponController.ValidateDefinition(invalid));
        Assert.Throws<ArgumentException>(() => ShipWeaponController.ValidateDefinition(weapon with { AttackSpeed = 61 }));
        Assert.DoesNotThrow(() => ShipWeaponController.ValidateDefinition(weapon with { AttackSpeed = 60 }));
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(0)]
    public void GroupsUseIndependentCadenceAndPaySupply(byte mask)
    {
        var world = CreateWorld(laser: true);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            var energy = ship.ShipRuntime.Energy.Current;
            var health = ship.ShipRuntime.Health.Current;
            var shield = ship.ShipRuntime.Shield.Current;
            var smgItem = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_1")]!;
            var laserItem = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_2")]!;
            var smgDefinition = (WeaponItemDefinition)smgItem.ItemDefinition;
            var laserDefinition = (WeaponItemDefinition)laserItem.ItemDefinition;
            const int finalTick = 40;
            var smgCount = (mask & 1) == 0 ? 0 : 1 + (int)(finalTick * smgDefinition.AttackSpeed / SimulationTiming.StepsPerSecond);
            var laserCount = (mask & 2) == 0 ? 0 : 1 + (int)(finalTick * laserDefinition.AttackSpeed / SimulationTiming.StepsPerSecond);
            var energyPerShot = ((EnergySupplyDefinition)laserDefinition.Supply).EnergyPerShot;
            Assert.That(smgItem.WeaponRuntimeState!.Rounds, Is.GreaterThanOrEqualTo(smgCount));
            Assert.That(energy, Is.GreaterThanOrEqualTo(laserCount * energyPerShot));
            ship.SetInput(new(Vector2.Zero, 2, true, false, false, false, mask, ship.EquipmentController.Revision));
            for (var tick = 0; tick <= finalTick; tick++) weapons.Step(tick, _ => true);
            var smg = 0;
            var laser = 0;
            foreach (var shot in shots)
            {
                if (shot.Item == smgItem.Id.Value) smg++;
                else if (shot.Item == laserItem.Id.Value) laser++;
                else Assert.Fail("A weapon outside the requested groups fired.");
                Assert.That(shot.Hit, Is.False);
                Assert.That(shot.ShieldContact, Is.False);
            }
            Assert.That(smg, Is.EqualTo(smgCount));
            Assert.That(laser, Is.EqualTo(laserCount));
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(energy - laserCount * energyPerShot));
            Assert.That(smgItem.WeaponRuntimeState.Rounds, Is.EqualTo(((AmmunitionSupplyDefinition)smgDefinition.Supply).AmmoCapacity - smgCount));
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(health));
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(shield));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void BothMembershipFiresOnceAndMuzzlesUseAuthoritativeTransform()
    {
        var world = CreateWorld(laser: true);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            var equipment = ship.EquipmentController;
            var slot = equipment.FindSlot("weapon_2");
            var laser = equipment.EquipmentSnapshot.Slots[slot]!;
            equipment.ApplyWeaponGroupDefinition(["weapon_2"], ["weapon_2"]);
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            ship.GlobalPosition = new(10000, 10000);
            ship.GlobalRotation = MathF.PI / 2;
            ship.SetInput(new(Vector2.Zero, -1, true, false, false, false, 3, equipment.Revision));
            weapons.Step(0, _ => true);
            weapons.Step(0, _ => true);
            var nextShotTick = (int)Math.Ceiling(SimulationTiming.StepsPerSecond / ((WeaponItemDefinition)laser.ItemDefinition).AttackSpeed);
            for (var tick = 1; tick <= nextShotTick; tick++) weapons.Step(tick, _ => true);
            Assert.That(shots.Count, Is.EqualTo(2));
            for (var i = 0; i < shots.Count; i++)
            {
                var shot = shots[i];
                Assert.That(shot.Item, Is.EqualTo(laser.Id.Value));
                Assert.That(shot.Sequence, Is.EqualTo(i + 1));
                Assert.That(shot.Muzzle, Is.EqualTo(i % ship.ShipRuntime.WeaponFixturePoints.Count));
                var origin = ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[shot.Muzzle];
                Assert.That(shot.Origin.DistanceTo(origin), Is.LessThan(.001f));
                Assert.That((shot.Endpoint - origin).Normalized().Dot(ship.GlobalTransform.X.Normalized()), Is.GreaterThan(.999f));
                Assert.That(shot.Endpoint.DistanceTo(origin), Is.EqualTo(((WeaponItemDefinition)laser.ItemDefinition).Range).Within(.01));
            }
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void StaleConfigurationUnreadyPeerAndMissingPowerCannotFire()
    {
        var world = CreateWorld();
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            Configure(weapons, _ => Assert.Fail("Rejected input fired."));
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 3, ship.EquipmentController.Revision - 1));
            weapons.Step(0, _ => true);
            ship.SetInput(ship.ShipInputState with { WeaponRevision = ship.EquipmentController.Revision });
            weapons.Step(1, _ => false);
            EquipmentTransitions.Remove(ship, "reactor");
            EquipmentTransitions.Remove(ship, "battery");
            ship.SetInput(ship.ShipInputState with { WeaponRevision = ship.EquipmentController.Revision });
            ship.ShipRuntime.CommitConfiguration(2);
            weapons.Step(2, _ => true);
            Assert.That(weapons.AcceptedCount, Is.Zero);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void NearestWorldBlockerWinsAndOriginInsideStillHits()
    {
        var world = CreateWorld(laser: true);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var near = PhysicsServer2D.BodyCreate();
        var far = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            var ship = world.Players[1].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            ship.ForceUpdateTransform();
            ship.EquipmentController.ApplyWeaponGroupDefinition(["weapon_2"], []);
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            var origin = ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[0];
            PhysicsServer2D.ShapeSetData(shape, 10f);
            AddBlocker(near, shape, ship, origin + Vector2.Right * 100);
            AddBlocker(far, shape, ship, origin + Vector2.Right * 200);
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision));
            weapons.Step(0, _ => true);
            Assert.That(shots.Count, Is.EqualTo(1));
            Assert.That(shots[0].Hit, Is.True);
            Assert.That(shots[0].TargetContact, Is.False);
            Assert.That(shots[0].ShieldContact, Is.False);
            Assert.That(shots[0].Endpoint.DistanceTo(origin + Vector2.Right * 90), Is.LessThan(.01));
            var nextOrigin = ship.GlobalTransform * ship.ShipRuntime.WeaponFixturePoints[1 % ship.ShipRuntime.WeaponFixturePoints.Count];
            PhysicsServer2D.BodySetState(near, PhysicsServer2D.BodyState.Transform, new Transform2D(0, nextOrigin));
            weapons.Step(20, _ => true);
            Assert.That(shots[1].Hit, Is.True);
            Assert.That(shots[1].Endpoint.DistanceTo(nextOrigin), Is.LessThan(.01));
            Assert.That(shots[1].Normal.Dot(Vector2.Left), Is.GreaterThan(.99));
        }
        finally
        {
            PhysicsServer2D.FreeRid(near); PhysicsServer2D.FreeRid(far); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [TestCase(true, true, false)]
    [TestCase(false, true, false)]
    [TestCase(true, false, false)]
    [TestCase(true, true, true)]
    [TestCase(false, true, true)]
    [TestCase(true, false, true)]
    public void ShieldContactRecordsDamageTimeAvailability(bool charged, bool powered, bool boosted)
    {
        var world = CreateWorld(laser: true);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var shooter = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            target.ShipRuntime.SetFaction(2);
            target.ShipRuntime.SetShieldCurrent(charged ? target.ShipRuntime.Shield.Capacity : 0);
            if (!powered)
            {
                EquipmentTransitions.Remove(target, "reactor");
                EquipmentTransitions.Remove(target, "battery");
                target.ShipRuntime.CommitConfiguration(0);
            }
            shooter.GlobalPosition = new(10000, 10000);
            shooter.EquipmentController.ApplyWeaponGroupDefinition(["weapon_2"], []);
            var laser = (WeaponItemDefinition)shooter.EquipmentController.EquipmentSnapshot.Slots[shooter.EquipmentController.FindSlot("weapon_2")]!.ItemDefinition;
            if (boosted) shooter.ShipRuntime.SetStatModifiers(new(sMPGWM.Scripts.StatSystem.StatContributionKind.Player, 1),
                [new(sMPGWM.Scripts.StatSystem.ShipStat.WeaponDamage, sMPGWM.Scripts.StatSystem.StatModifierOperation.Increased, 1)]);
            var damage = shooter.ShipWeaponController.GetEffectiveValues(shooter.EquipmentController.FindSlot("weapon_2")).Damage;
            Assert.That(damage, Is.EqualTo(laser.Damage * (boosted ? 2 : 1)));
            var origin = shooter.GlobalTransform * shooter.ShipRuntime.WeaponFixturePoints[0];
            PhysicsServer2D.ShapeSetData(shape, 10f);
            AddBlocker(body, shape, shooter, origin + Vector2.Right * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(body, target.GetInstanceId());
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            weapons.EntityIndex = id => id == target.EntityId ? 2 : 1;
            target.GlobalRotation = .65f;
            var shield = target.ShipRuntime.Shield.Current;
            var health = target.ShipRuntime.Health.Current;
            var downtime = target.ShipRuntime.ShieldDowntimeDeadline;
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, shooter.EquipmentController.Revision));
            weapons.Step(0, _ => true);
            Assert.That(shots.Count, Is.EqualTo(1));
            Assert.That(shots[0].Hit, Is.True);
            Assert.That(shots[0].TargetContact, Is.True);
            Assert.That(shots[0].ShieldContact, Is.EqualTo(charged && powered));
            Assert.That(shots[0].ShieldImpact, Is.EqualTo(charged && powered
                ? new ShieldImpact(2, target.ToLocal(shots[0].Endpoint)) { Revision = target.ShipRuntime.Revision } : default));
            var state = new ShipGameplaySyncState();
            target.CaptureGameplaySyncState(state);
            Assert.That(state.LatestShieldContact, Is.EqualTo(charged && powered
                ? new ShieldContact(state.Revision, shots[0].ShieldImpact.LocalPoint) : default));
            Assert.That(target.ShipRuntime.Shield.Current, Is.EqualTo(charged && powered ? shield - damage : shield));
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(charged && powered ? health : health - damage * 100 / (100 + target.ShipRuntime.ResolvedShipStats.Armor)).Within(1e-9));
            Assert.That(target.ShipRuntime.ShieldDowntimeDeadline, Is.EqualTo(downtime));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    private static void AddBlocker(Rid body, Rid shape, ShipController ship, Vector2 position)
    {
        PhysicsServer2D.BodySetMode(body, PhysicsServer2D.BodyMode.Static);
        PhysicsServer2D.BodyAddShape(body, shape);
        PhysicsServer2D.BodySetState(body, PhysicsServer2D.BodyState.Transform, new Transform2D(0, position));
        PhysicsServer2D.BodySetSpace(body, ship.GetWorld2D().Space);
    }

    [Test]
    public void LivingAllyIsExcludedButItsWreckBlocks()
    {
        var world = CreateWorld(laser: true);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var shooter = world.Players[1].ControlledShip!;
            var ally = world.Players[2].ControlledShip!;
            shooter.GlobalPosition = new(10000, 10000);
            shooter.EquipmentController.ApplyWeaponGroupDefinition(["weapon_2"], []);
            var origin = shooter.GlobalTransform * shooter.ShipRuntime.WeaponFixturePoints[0];
            PhysicsServer2D.ShapeSetData(shape, 50f);
            PhysicsServer2D.BodySetMode(ally.GetRid(), PhysicsServer2D.BodyMode.Static);
            PhysicsServer2D.BodyAddShape(ally.GetRid(), shape);
            ally.GlobalPosition = origin + Vector2.Right * 100;
            ally.ForceUpdateTransform();
            PhysicsServer2D.BodySetState(ally.GetRid(), PhysicsServer2D.BodyState.Transform, new Transform2D(0, origin + Vector2.Right * 100));
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, shooter.EquipmentController.Revision));
            weapons.Step(0, _ => true);
            Assert.That(shots[0].Hit, Is.False);
            ally.ShipRuntime.SetCondition(GameplayDefinitions.Current.Conditions.GetById("dead"), true);
            var nextOrigin = shooter.GlobalTransform * shooter.ShipRuntime.WeaponFixturePoints[1 % shooter.ShipRuntime.WeaponFixturePoints.Count];
            ally.GlobalPosition = nextOrigin + Vector2.Right * 100;
            ally.ForceUpdateTransform();
            PhysicsServer2D.BodySetState(ally.GetRid(), PhysicsServer2D.BodyState.Transform, new Transform2D(0, ally.GlobalPosition));
            weapons.Step(20, _ => true);
            Assert.That(shots[1].Hit, Is.True);
            Assert.That(shots[1].TargetContact, Is.False);
        }
        finally { world.Clear(); world.Free(); PhysicsServer2D.FreeRid(shape); }
    }

    [Test]
    public void LongRangeLaserOpensOnHullAndDrawsTheFighterIntoPursuit()
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var shooter = world.Players[1].ControlledShip!;
        FitLaser(shooter);
        shooter.Teleport(new(10000, 10000), 0, Vector2.Zero);
        // Outside the fighter's weapon range, inside its retreat range and the player's laser range.
        var enemy = world.AgentSpawner.Spawn("alien_fighter", shooter.GlobalPosition + Vector2.Right * 680, 0, 2);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, abilities);
        Configure(weapons, _ => { });
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            PhysicsServer2D.ShapeSetData(shape, 30f);
            PhysicsServer2D.BodySetMode(enemy.GetRid(), PhysicsServer2D.BodyMode.Static);
            PhysicsServer2D.BodyAddShape(enemy.GetRid(), shape);
            PhysicsServer2D.BodySetState(enemy.GetRid(), PhysicsServer2D.BodyState.Transform, enemy.GlobalTransform);
            const int hit = 10;
            var agent = enemy.Agent!;
            agent.Step(world, abilities, hit);
            Assert.That(agent.CaptureState().TargetInstance, Is.EqualTo(Guid.Empty));
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 2, shooter.EquipmentController.Revision));
            weapons.Step(hit, _ => true);
            var runtime = enemy.ShipRuntime;
            Assert.That(runtime.Health.Current, Is.LessThan(runtime.Health.Capacity));
            Assert.That(runtime.Shield.Current, Is.EqualTo(runtime.Shield.Capacity));

            var reaction = hit + GameConfig.EnemyReactionTicks;
            agent.Step(world, abilities, hit + 1);
            agent.Step(world, abilities, reaction - 1);
            Assert.That(runtime.ShieldProtectionAvailable, Is.False);
            agent.Step(world, abilities, reaction);
            Assert.That(runtime.ShieldProtectionAvailable, Is.True);
            Assert.That(enemy.ShipInputState.Direction, Is.EqualTo(Vector2.Left));
            Assert.That(enemy.ShipInputState.FireMask, Is.Zero);
            agent.Step(world, abilities, hit + GameConfig.EnemyDamageAlertTicks);
            Assert.That(runtime.ShieldProtectionAvailable, Is.True, "Normal pursuit continues inside retreat range.");
            shooter.GlobalPosition -= Vector2.Right * 300;
            agent.Step(world, abilities, hit + GameConfig.EnemyDamageAlertTicks + 1);
            Assert.That(runtime.ShieldProtectionAvailable, Is.False);
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }

    [TestCase(-1)]
    [TestCase(1)]
    public void StrafingDodgesEnemyLaserUntilTheFighterCatchesUp(int direction)
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var target = world.Players[1].ControlledShip!;
        var origin = new Vector2(10000, 10000);
        var enemy = world.AgentSpawner.Spawn("alien_fighter", origin, 0, 2);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, abilities);
        var shots = new List<AcceptedShot>();
        Configure(weapons, shots.Add);
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            PhysicsServer2D.ShapeSetData(shape, 30f);
            PhysicsServer2D.BodySetMode(target.GetRid(), PhysicsServer2D.BodyMode.Static);
            PhysicsServer2D.BodyAddShape(target.GetRid(), shape);
            var delay = GameConfig.EnemyAimDelayTicks;
            var shotInterval = (int)Math.Ceiling(SimulationTiming.StepsPerSecond / enemy.Definition.Enemy!.Weapon.AttackSpeed);
            for (var tick = 0; tick <= 2 * delay + shotInterval; tick++)
            {
                target.GlobalPosition = origin + new Vector2(200, direction * 6 * Math.Min(tick, delay));
                target.ForceUpdateTransform();
                PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, target.GlobalTransform);
                enemy.Agent!.Step(world, abilities, tick);
                enemy.Simulate(new SimulationStep(tick));
                weapons.Step(tick, _ => false);
            }
            Assert.That(shots.Count, Is.GreaterThan(1));
            Assert.That(shots[0].Tick, Is.EqualTo(delay));
            Assert.That(shots[0].Hit, Is.False);
            Assert.That(shots[^1].Hit, Is.True);
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }

    [TestCase("alien_frigate", "heavy_canon_standard", "plasma_standard", 1, false)]
    [TestCase("alien_destroyer", "standard_rocket", "laser_standard", 2, true)]
    public void EnemyAgentsFireTheirPrimaryProjectileAndAutomaticTurrets(string shipId, string projectileId,
        string turretProfile, int turretCount, bool guided)
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, new("fighter"));
        var target = world.Players[1].ControlledShip!;
        var enemy = world.AgentSpawner.Spawn(shipId, new(10000, 10000), 0, 2);
        target.GlobalPosition = enemy.GlobalPosition + Vector2.Right * 400;
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, abilities);
        var shots = new List<AcceptedShot>();
        Configure(weapons, shots.Add);
        weapons.EntityIndex = id => id == enemy.EntityId ? 2 : 1;

        var agent = enemy.Agent!;
        var reaction = GameConfig.EnemyReactionTicks;
        for (var tick = 0; tick < reaction; tick++)
        {
            agent.Step(world, abilities, tick);
            weapons.Step(tick, _ => false);
        }
        Assert.That(shots, Is.Empty);
        agent.Step(world, abilities, reaction);
        weapons.Step(reaction, _ => false);
        Assert.That(world.Projectiles.Count, Is.Zero);
        Assert.That(shots, Has.Count.EqualTo(turretCount));
        var profile = GameplayDefinitions.Current.WeaponPresentations.GetById(turretProfile).Index;
        for (var i = 0; i < shots.Count; i++)
        {
            Assert.That(shots[i].TurretOwner, Is.EqualTo(2));
            Assert.That(shots[i].TurretIndex, Is.EqualTo(i));
            Assert.That(shots[i].Profile, Is.EqualTo(profile));
        }

        var delay = GameConfig.EnemyAimDelayTicks;
        for (var tick = reaction + 1; tick <= delay; tick++)
        {
            agent.Step(world, abilities, tick);
            weapons.Step(tick, _ => false);
        }
        Assert.That(world.Projectiles.Count, Is.EqualTo(1));
        var flight = world.Projectiles.Active[0];
        Assert.That(flight.Definition?.Id, Is.EqualTo(projectileId));
        Assert.That(flight.ShooterId, Is.EqualTo(enemy.EntityId));
        Assert.That(flight.Origin, Is.EqualTo(enemy.GlobalTransform * enemy.ShipRuntime.WeaponFixturePoints[0]));
        Assert.That(flight.Target.ShipId, Is.EqualTo(guided ? target.EntityId : null));

        target.GlobalPosition += Vector2.Down * 100;
        weapons.Step(delay + 1, _ => false);
        Assert.That(world.Projectiles.Count, Is.EqualTo(1));
        var velocity = world.Projectiles.Active[0].Velocity;
        if (guided) Assert.That(flight.Velocity.AngleTo(velocity), Is.Positive);
        else Assert.That(velocity, Is.EqualTo(flight.Velocity));
    }

    [Test]
    public void EnemyLaserCadenceAndShotIdentitySurviveWorldRestorationWithoutItems()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        root.AddChild(restored);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        using var resumedAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var resumed = new WeaponSimulation(restored, resumedAbilities);
        try
        {
            // Tier two can sustain the full 15 shots per second through the restore.
            var ship = world.AgentSpawner.Spawn("alien_fighter_t2", new(10000, 10000), 0, 2);
            Assert.That(ship.Definition.Enemy!.Weapon.SupplyMode, Is.EqualTo(EnemyWeaponSupplyMode.Energy));
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            weapons.EntityIndex = _ => 1;
            var fire = new ShipInputState(Vector2.Zero, 0, true, false, false, true, 1);
            ship.SetInput(fire);
            const int lastShot = 240;
            for (var tick = 0; tick <= lastShot; tick++)
            {
                ship.ShipRuntime.AdvanceResources(tick);
                weapons.Step(tick, _ => false);
            }
            Assert.That(ship.ShipRuntime.Energy.Current, Is.EqualTo(18));
            Assert.That(shots.Count, Is.EqualTo(61));
            Assert.That(shots[^1].Tick, Is.EqualTo(lastShot));
            var presentations = GameplayDefinitions.Current.WeaponPresentations.All;
            Assert.That(presentations[shots[0].Profile].Id, Is.EqualTo("laser_standard"));
            Assert.That(shots[0].Muzzle, Is.Zero);
            Assert.That(shots[1].Muzzle, Is.EqualTo(1));
            Assert.That(sMPGWM.Scripts.NetworkSystem.ShotEventCodec.IsValid(shots[0], presentations.Count), Is.True);
            Assert.That(world.ItemStore.IsEmpty, Is.True);
            restored.RestoreState(world.CaptureState(lastShot, 0));
            Assert.That(restored.ItemStore.IsEmpty, Is.True);
            Configure(resumed, shots.Add);
            resumed.EntityIndex = _ => 1;
            var restoredShip = restored.Entities[ship.EntityId];
            Assert.That(restoredShip.ShipRuntime.Energy.Current, Is.EqualTo(18));
            restoredShip.SetInput(fire);
            for (var tick = lastShot + 1; tick <= lastShot + 4; tick++)
            {
                restoredShip.ShipRuntime.AdvanceResources(tick);
                resumed.MaintainReloads(tick);
                resumed.Step(tick, _ => false);
            }
            Assert.That(shots.Count, Is.EqualTo(62));
            Assert.That(shots[^1].Tick, Is.EqualTo(lastShot + 4));
            Assert.That(shots[^1].Sequence, Is.EqualTo(62));
            Assert.That(shots[^1].Item, Is.EqualTo(shots[0].Item));
            Assert.That(shots[^1].Profile, Is.EqualTo(shots[0].Profile));
            Assert.That(shots[^1].Muzzle, Is.EqualTo(1));
        }
        finally { world.Clear(); world.Free(); restored.Clear(); restored.Free(); }
    }

    [Test]
    public void UnequippedWeaponRetainsCadenceThroughWorldRestorationAndReequip()
    {
        var source = CreateWorld(laser: true);
        var restored = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(restored);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(source, weaponsAbilities);
        using var restoredWeaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var restoredWeapons = new WeaponSimulation(restored, restoredWeaponsAbilities);
        try
        {
            var owner = source.Players[1];
            var ship = owner.ControlledShip!;
            ship.EquipmentController.ApplyWeaponGroupDefinition(["weapon_2"], []);
            Configure(weapons, _ => { });
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision));
            weapons.Step(0, _ => true);
            var slot = ship.EquipmentController.FindSlot("weapon_2");
            var item = ship.EquipmentController.EquipmentSnapshot.Slots[slot]!;
            var nextEligibleTick = SimulationTiming.StepsPerSecond / ((WeaponItemDefinition)item.ItemDefinition).AttackSpeed;
            var nextShotTick = (long)Math.Ceiling(nextEligibleTick);
            var empty = -1;
            for (var i = 0; i < owner.ControlledShip!.InventoryController.Capacity; i++)
                if (owner.ControlledShip!.InventoryController.InventorySnapshot.Slots[i] == null) { empty = i; break; }
            Assert.That(empty, Is.GreaterThanOrEqualTo(0));
            Assert.That(source.ItemStore.TransferItem(item.Id, new(ship.EquipmentController.ItemContainer.Id, slot),
                new(owner.ControlledShip!.InventoryController.ItemContainer.Id, empty), ship.EquipmentController.Revision, owner.ControlledShip!.InventoryController.Revision), Is.EqualTo(TransferResult.Success));
            restored.RestoreState(source.CaptureState(0, 0));
            var restoredOwner = restored.Players[1];
            var restoredShip = restoredOwner.ControlledShip!;
            var restoredItem = restoredOwner.ControlledShip!.InventoryController.InventorySnapshot.Slots[empty]!;
            Assert.That(restoredItem.WeaponRuntimeState!.Sequence, Is.EqualTo(1));
            Assert.That(restoredItem.WeaponRuntimeState.NextEligibleTick, Is.EqualTo(nextEligibleTick));
            Assert.That(restored.ItemStore.TransferItem(restoredItem.Id, new(restoredOwner.ControlledShip!.InventoryController.ItemContainer.Id, empty),
                new(restoredShip.EquipmentController.ItemContainer.Id, slot), restoredOwner.ControlledShip!.InventoryController.Revision, restoredShip.EquipmentController.Revision), Is.EqualTo(TransferResult.Success));
            restoredShip.EquipmentController.ApplyWeaponGroupDefinition(["weapon_2"], []);
            var shots = new List<AcceptedShot>();
            Configure(restoredWeapons, shots.Add);
            restoredShip.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, restoredShip.EquipmentController.Revision));
            for (var tick = 1; tick < nextShotTick; tick++) restoredWeapons.Step(tick, _ => true);
            Assert.That(shots, Is.Empty, "Unequipping and restoration must not shorten the cooldown.");
            restoredWeapons.Step(nextShotTick, _ => true);
            Assert.That(shots.Count, Is.EqualTo(1));
            Assert.That(shots[0].Sequence, Is.EqualTo(2));
            Assert.That(shots[0].Tick, Is.EqualTo(nextShotTick));
            Assert.That(shots[0].Item, Is.EqualTo(item.Id.Value));
        }
        finally { restored.Clear(); restored.Free(); source.Clear(); source.Free(); }
    }

    [Test]
    public void CapturedItemsKeepIndependentCadenceAfterSourceContinuesFiring()
    {
        var world = CreateWorld(laser: true);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            Configure(weapons, _ => { });
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 3, ship.EquipmentController.Revision));
            weapons.Step(0, _ => true);
            var captured = ship.EquipmentController.ItemStore.Capture(ship.EquipmentController.ItemContainer);
            for (var tick = 1; tick <= 40; tick++) weapons.Step(tick, _ => true);
            var slot = ship.EquipmentController.FindSlot("weapon_1");
            Assert.That(captured.Slots[slot]!.WeaponRuntimeState!.Sequence, Is.EqualTo(1));
            var current = ship.EquipmentController.EquipmentSnapshot.Slots[slot]!;
            var rate = ((WeaponItemDefinition)current.ItemDefinition).AttackSpeed;
            Assert.That(current.WeaponRuntimeState!.Sequence, Is.EqualTo(1 + (long)(40 * rate / SimulationTiming.StepsPerSecond)));
        }
        finally { world.Clear(); world.Free(); }
    }

    private static void FitLaser(ShipController ship)
    {
        var equipment = ship.EquipmentController;
        var slot = equipment.FindSlot("weapon_2");
        ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, slot);
        ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, slot, "laser_mk2");
        equipment.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);
        ship.ShipRuntime.CommitConfiguration(0);
    }

    private static GameWorld CreateWorld(bool laser = false)
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        if (laser) FitLaser(world.Players[1].ControlledShip!);
        return world;
    }

    [Test]
    public void MagazineCompletesAtAuthoredDeadlineBeforeFiringInFullPipeline()
    {
        var world = CreateWorld();
        using var abilities = new sMPGWM.Scripts.AbilitySystem.AbilityRuntime(GameplayDefinitions.Current);
        using var simulation = new GameplaySimulation(world, abilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            var shots = new List<AcceptedShot>();
            Configure(simulation.WeaponSimulation, shots.Add);
            ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision));
            var item = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_1")]!;
            var definition = (WeaponItemDefinition)item.ItemDefinition;
            var ammunition = (AmmunitionSupplyDefinition)definition.Supply;
            var lastMagazineTick = (long)Math.Ceiling((ammunition.AmmoCapacity - 1) * SimulationTiming.StepsPerSecond / definition.AttackSpeed);
            var deadline = lastMagazineTick + SimulationTiming.MillisecondsToTicks(ammunition.ReloadDurationMs);
            for (var tick = 0; tick <= deadline; tick++) simulation.Step(tick, _ => true, (_, _, _) => { });
            Assert.That(shots.Count, Is.EqualTo(ammunition.AmmoCapacity + 1));
            Assert.That(shots[ammunition.AmmoCapacity - 1].Tick, Is.EqualTo(lastMagazineTick));
            Assert.That(shots[ammunition.AmmoCapacity].Tick, Is.EqualTo(deadline));
            var state = item.WeaponRuntimeState!;
            Assert.That(state.Rounds, Is.EqualTo(ammunition.AmmoCapacity - 1));
            Assert.That(state.IsReloading, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void AcceptedHitsTradeWithoutCosmeticConsumer()
    {
        var world = CreateWorld(laser: true);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var firstBody = PhysicsServer2D.BodyCreate();
        var secondBody = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var first = world.Players[1].ControlledShip!;
            var second = world.Players[2].ControlledShip!;
            FitLaser(second);
            second.ShipRuntime.SetFaction(2);
            first.GlobalPosition = new(10000, 10000);
            second.GlobalPosition = new(10000, 20000);
            PhysicsServer2D.ShapeSetData(shape, 20f);
            foreach (var ship in new[] { first, second })
            {
                ship.ShipRuntime.SetShieldCurrent(0);
                ship.ShipRuntime.SetHealthCurrent(1);
                ship.EquipmentController.ApplyWeaponGroupDefinition(["weapon_2"], []);
                ship.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision));
            }
            AddBlocker(firstBody, shape, first, first.GlobalTransform * first.ShipRuntime.WeaponFixturePoints[0] + Vector2.Right * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(firstBody, second.GetInstanceId());
            AddBlocker(secondBody, shape, second, second.GlobalTransform * second.ShipRuntime.WeaponFixturePoints[0] + Vector2.Right * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(secondBody, first.GetInstanceId());
            Configure(weapons, _ => { });
            weapons.Accepted = null;
            weapons.Step(0, _ => true);
            Assert.That(weapons.AcceptedCount, Is.EqualTo(2));
            Assert.That(first.ShipRuntime.IsAlive, Is.False);
            Assert.That(second.ShipRuntime.IsAlive, Is.False);
            Assert.That(first.Velocity, Is.EqualTo(Vector2.Zero));
            Assert.That(second.Velocity, Is.EqualTo(Vector2.Zero));
        }
        finally
        {
            PhysicsServer2D.FreeRid(firstBody); PhysicsServer2D.FreeRid(secondBody); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void MixedWeaponGroupRebuildsExclusionsForEachTargetMask()
    {
        var world = CreateWorld(laser: true);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, abilities);
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            world.ApproveSpawn(3, PlayerStartupData.Create());
            var shooter = world.Players[1].ControlledShip!;
            var ally = world.Players[2].ControlledShip!;
            var enemy = world.Players[3].ControlledShip!;
            enemy.ShipRuntime.SetFaction(2);
            shooter.GlobalPosition = new(10000, 10000);
            var equipment = shooter.EquipmentController;
            var container = equipment.ItemContainer;
            var slots = (ItemEntity?[])container.Entities.Clone();
            var index = equipment.FindSlot("weapon_2");
            var laser = slots[index]!;
            var definition = (WeaponItemDefinition)laser.ItemDefinition;
            shooter.ShipRuntime.SetAttackPermissions(TargetCategories.Allied);
            var firstIndex = equipment.FindSlot("weapon_1");
            var first = slots[firstIndex]!;
            var firstDefinition = (WeaponItemDefinition)first.ItemDefinition;
            slots[firstIndex] = new ItemEntity(first.Id, firstDefinition with { Targets = TargetCategories.Enemy }, 1);
            slots[index] = new ItemEntity(laser.Id, definition with { Targets = TargetCategories.Allied }, 1);
            Assert.That(world.ItemStore.Confirm([new(container, slots, container.Revision + 1)]), Is.True);

            var origin = shooter.GlobalTransform * shooter.ShipRuntime.WeaponFixturePoints[0];
            PhysicsServer2D.ShapeSetData(shape, 35f);
            foreach (var target in new[] { ally, enemy })
            {
                target.GlobalPosition = origin + Vector2.Right * (target == ally ? 100 : 240);
                target.ForceUpdateTransform();
                PhysicsServer2D.BodySetMode(target.GetRid(), PhysicsServer2D.BodyMode.Static);
                PhysicsServer2D.BodyAddShape(target.GetRid(), shape);
                PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, target.GlobalTransform);
            }
            var allyShield = ally.ShipRuntime.Shield.Current;
            var enemyShield = enemy.ShipRuntime.Shield.Current;
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 3, equipment.Revision));
            weapons.Step(0, _ => true);
            Assert.That(shots, Has.Count.EqualTo(2));
            Assert.That(shots[0].Endpoint.X, Is.GreaterThan(origin.X + 180));
            Assert.That(shots[1].Endpoint.X, Is.LessThan(origin.X + 130));
            Assert.That(ally.ShipRuntime.Shield.Current, Is.LessThan(allyShield));
            Assert.That(enemy.ShipRuntime.Shield.Current, Is.LessThan(enemyShield));
        }
        finally
        {
            PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void LaterSameTickHitSeesShieldDepletedByEarlierSlot()
    {
        var world = CreateWorld(laser: true);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var shooter = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            target.ShipRuntime.SetFaction(2);
            var firstWeapon = shooter.EquipmentController.EquipmentSnapshot.Slots[shooter.EquipmentController.FindSlot("weapon_1")]!;
            var secondWeapon = shooter.EquipmentController.EquipmentSnapshot.Slots[shooter.EquipmentController.FindSlot("weapon_2")]!;
            target.ShipRuntime.SetShieldCurrent(((WeaponItemDefinition)firstWeapon.ItemDefinition).Damage);
            var secondDamage = ((WeaponItemDefinition)secondWeapon.ItemDefinition).Damage;
            shooter.GlobalPosition = new(10000, 10000);
            PhysicsServer2D.ShapeSetData(shape, 50f);
            AddBlocker(body, shape, shooter, shooter.GlobalTransform * shooter.ShipRuntime.WeaponFixturePoints[0] + Vector2.Right * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(body, target.GetInstanceId());
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            var health = target.ShipRuntime.Health.Current;
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 3, shooter.EquipmentController.Revision));
            weapons.Step(0, _ => true);
            Assert.That(shots.Count, Is.EqualTo(2));
            Assert.That(shots[0].Item, Is.EqualTo(firstWeapon.Id.Value));
            Assert.That(shots[0].ShieldContact, Is.True);
            Assert.That(shots[1].ShieldContact, Is.False);
            Assert.That(shots[1].Item, Is.EqualTo(secondWeapon.Id.Value));
            Assert.That(target.ShipRuntime.Shield.Current, Is.Zero);
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(health - secondDamage * 100 / (100 + target.ShipRuntime.ResolvedShipStats.Armor)).Within(1e-9));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    private static void Configure(WeaponSimulation weapons, Action<AcceptedShot> accepted)
    {
        var session = Guid.NewGuid();
        weapons.Session = () => session;
        weapons.EntityIndex = _ => 0;
        weapons.Accepted = accepted;
    }
}
