using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class WeaponSimulationTests
{
    [Test]
    public void EnergyPublicationIncludesCommittedShotSequence()
    {
        var world = CreateWorld();
        using var weapons = new WeaponSimulation(world);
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
        using var weapons = new WeaponSimulation(world);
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
        using var weapons = new WeaponSimulation(world);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            ship.GlobalPosition = new(10000, 10000);
            ship.EquipmentController.ApplyWeaponGroupDefinition(["weapon_3"], []);
            var item = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_3")]!;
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
            query.Prepare(world, ship);
            var hit = query.Cast(ship, ship.GlobalPosition, ship.GlobalPosition + Vector2.Right * 500);
            Assert.That(hit.Target, Is.SameAs(target));
            var first = hit.Position;
            target.GlobalPosition += Vector2.Right * 100;
            target.ForceUpdateTransform();
            PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, new Transform2D(0, target.GlobalPosition));
            hit = query.Cast(ship, ship.GlobalPosition, ship.GlobalPosition + Vector2.Right * 500);
            Assert.That(hit.Target, Is.SameAs(target));
            Assert.That(hit.Position.X - first.X, Is.EqualTo(100).Within(.01));
            var origin = ship.GlobalPosition;
            var endpoint = origin + Vector2.Right * 500;
            for (var i = 0; i < 100; i++) query.Cast(ship, origin, endpoint);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 1000; i++) query.Cast(ship, origin, endpoint);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero, "Warmed hits must not allocate result dictionaries.");
            Assert.That(query.Cast(ship, origin, origin + Vector2.Left * 500).Hit, Is.False);
            var inside = query.Cast(ship, target.GlobalPosition, endpoint);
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
                var actual = query.Cast(ship, point, point);
                Assert.That(actual.Hit, Is.EqualTo(expected.Count != 0));
                if (actual.Hit) Assert.That(actual.Position, Is.EqualTo(expected["position"].AsVector2()));
            }
            target.ShipRuntime.SetFaction(ship.ShipRuntime.FactionId);
            query.Prepare(world, ship);
            Assert.That(query.Cast(ship, origin, endpoint).Hit, Is.False, "Updated alliances must refresh exclusions.");
        }
        finally
        {
            PhysicsServer2D.FreeRid(pickup); PhysicsServer2D.FreeRid(area); PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
            parent?.Free();
        }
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
        var world = CreateWorld();
        using var weapons = new WeaponSimulation(world);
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
        var world = CreateWorld();
        using var weapons = new WeaponSimulation(world);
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
        using var weapons = new WeaponSimulation(world);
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
        var world = CreateWorld();
        using var weapons = new WeaponSimulation(world);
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
        var world = CreateWorld();
        using var weapons = new WeaponSimulation(world);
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
            var shield = target.ShipRuntime.Shield.Current;
            var health = target.ShipRuntime.Health.Current;
            var downtime = target.ShipRuntime.ShieldDowntimeDeadline;
            shooter.SetInput(new(Vector2.Zero, 0, false, false, false, false, 1, shooter.EquipmentController.Revision));
            weapons.Step(0, _ => true);
            Assert.That(shots.Count, Is.EqualTo(1));
            Assert.That(shots[0].Hit, Is.True);
            Assert.That(shots[0].ShieldContact, Is.EqualTo(charged && powered));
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
        var world = CreateWorld();
        using var weapons = new WeaponSimulation(world);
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
        }
        finally { world.Clear(); world.Free(); PhysicsServer2D.FreeRid(shape); }
    }

    [Test]
    public void EnemyLaserCadenceAndShotIdentitySurviveWorldRestorationWithoutItems()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        root.AddChild(world);
        root.AddChild(restored);
        using var weapons = new WeaponSimulation(world);
        using var resumed = new WeaponSimulation(restored);
        try
        {
            var ship = world.AgentSpawner.Spawn("alien_fighter", new(10000, 10000), 0, 2);
            Assert.That(ship.Definition.Enemy!.Weapon.SupplyMode, Is.EqualTo(EnemyWeaponSupplyMode.Energy));
            var shots = new List<AcceptedShot>();
            Configure(weapons, shots.Add);
            weapons.EntityIndex = _ => 1;
            var fire = new ShipInputState(Vector2.Zero, 0, true, false, false, true, 1);
            ship.SetInput(fire);
            const int lastShot = 240;
            for (var tick = 0; tick <= lastShot; tick++) weapons.Step(tick, _ => false);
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
            restored.Entities[ship.EntityId].SetInput(fire);
            for (var tick = lastShot + 1; tick <= lastShot + 4; tick++)
            {
                resumed.MaintainReloads(tick, _ => false);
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
        var source = CreateWorld();
        var restored = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(restored);
        using var weapons = new WeaponSimulation(source);
        using var restoredWeapons = new WeaponSimulation(restored);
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
        var world = CreateWorld();
        using var weapons = new WeaponSimulation(world);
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

    private static GameWorld CreateWorld()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.Players[1].ControlledShip!.EquipmentController.ApplyWeaponGroupDefinition(["weapon_1"], ["weapon_2"]);
        Charge(world.Players[1].ControlledShip!);
        return world;
    }

    private static void Charge(ShipController ship)
    {
        var stats = ship.ShipRuntime.BaseStats;
        ship.ShipRuntime.ApplyConfiguration(stats with { EnergyProduction = 1200 + stats.EnergyConsumption }, ship.ShipRuntime.InstalledShipConfiguration);
        ship.ShipRuntime.AdvanceResources(0);
        ship.ShipRuntime.ApplyConfiguration(stats, ship.ShipRuntime.InstalledShipConfiguration);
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
        var world = CreateWorld();
        using var weapons = new WeaponSimulation(world);
        var firstBody = PhysicsServer2D.BodyCreate();
        var secondBody = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var first = world.Players[1].ControlledShip!;
            var second = world.Players[2].ControlledShip!;
            Charge(second);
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
    public void LaterSameTickHitSeesShieldDepletedByEarlierSlot()
    {
        var world = CreateWorld();
        using var weapons = new WeaponSimulation(world);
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
