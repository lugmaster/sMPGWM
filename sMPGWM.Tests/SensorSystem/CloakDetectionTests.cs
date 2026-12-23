using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.SensorSystem;

[Category("Godot")]
public sealed class CloakDetectionTests
{
    [Test]
    public void HostilePlayersLoseLocksButReceiveFixedRadarSamplesAndAlliesKeepSupportTargeting()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.BindLocalPeer(1);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var observer = world.Players[1].ControlledShip!;
        var target = world.Players[2].ControlledShip!;
        var visuals = target.GetNode<Node2D>("ShipVisuals");
        observer.Position = Vector2.Zero;
        target.Position = new(200, 0);
        target.ShipRuntime.SetFaction(2);
        ItemFixture.Place(world.ItemStore, observer.EquipmentController.ItemContainer,
            observer.EquipmentController.FindSlot("radar_scanner"), "basic_radar_scanner");
        var moduleSlot = target.EquipmentController.FindSlot("hightech_slot_1");
        ItemFixture.Place(world.ItemStore, target.EquipmentController.ItemContainer, moduleSlot, "cloaking_device");
        target.AdvanceResources(new SimulationStep(0));
        using var sensors = new ShipSensorController(world);
        sensors.Bind(observer);
        sensors.HandleSelection(false, true);
        Assert.That(sensors.ScanTarget, Is.SameAs(target));
        var locked = ProjectileTarget.Select(world, observer, 2, _ => target.EntityId, TargetCategories.Enemy);
        Assert.That(locked.ShipId, Is.EqualTo(target.EntityId));
        var device = target.EquipmentController.EquipmentSnapshot.Slots[moduleSlot]!;
        target.ShipRuntime.StartCloak("cloak", 1, 40, 360, (long)device.Id.Value, device);
        Assert.That(sensors.ScanTarget, Is.Null);
        Assert.That(sensors.ContactCount, Is.Zero);
        Assert.That(visuals.Modulate.A, Is.Zero);
        Assert.That(ShipSensorController.CanScan(observer, target), Is.False);
        Assert.That(locked.TryGetPosition(world, observer.EntityId, 1, TargetCategories.Enemy, out _), Is.False);
        Assert.That(ProjectileTarget.Select(world, observer, 2, _ => target.EntityId, TargetCategories.Enemy), Is.EqualTo(default(ProjectileTarget)));
        Assert.That(ShipTargetPicker.Pick(world, target.DisplayedPosition), Is.Null);
        Assert.That(sensors.CloakPings.Length, Is.EqualTo(1));
        Assert.That(sensors.CloakPings[0], Is.EqualTo(new Vector2(200, 0)));
        var health = target.ShipRuntime.Health.Current;
        ProjectileBlast.Apply(world, target.GlobalPosition, 10, observer.EntityId, 1,
            TargetCategories.Enemy, TargetCategories.Enemy, null, 0, DamageRequest.Neutral(5), 1, new ShipController[10], out _);
        Assert.That(target.ShipRuntime.Health.Current, Is.LessThan(health));
        Assert.That(target.ShipRuntime.IsCloaked, Is.True);
        target.Position += new Vector2(0, 30);
        sensors.SelectAt(target.DisplayedPosition);
        Assert.That(sensors.ScanTarget, Is.Null);
        Assert.That(sensors.CloakPings[0], Is.EqualTo(new Vector2(200, 0)));
        using (var restored = new TestWorldContext())
        {
            restored.GameWorld.RestoreState(world.CaptureState(1, 0));
            var restoredTarget = restored.GameWorld.Players[2].ControlledShip!;
            Assert.That(restoredTarget.CloakPing, Is.EqualTo(target.CloakPing));
            Assert.That(restoredTarget.ShipRuntime.Hightech, Is.EqualTo(target.ShipRuntime.Hightech));
            Assert.That(restoredTarget.ShipRuntime.Health.Current, Is.EqualTo(target.ShipRuntime.Health.Current));
        }
        target.AdvanceResources(new SimulationStep(1 + CloakRadarSample.Duration));
        sensors.Refresh();
        Assert.That(sensors.CloakPings.Length, Is.Zero);
        target.AdvanceResources(new SimulationStep(1 + CloakRadarSample.Interval));
        sensors.Refresh();
        Assert.That(sensors.CloakPings[0], Is.EqualTo(target.Position));
        target.ShipRuntime.SetFaction(1);
        sensors.HandleSelection(true, true);
        Assert.That(sensors.ScanTarget, Is.SameAs(target));
        Assert.That(sensors.CloakPings.Length, Is.Zero);
        Assert.That(ShipTargetPicker.Pick(world, target.DisplayedPosition), Is.SameAs(target));
        Assert.That(visuals.Modulate.A, Is.InRange(.1f, .9f));
        ItemFixture.MoveAway(world.ItemStore, target.EquipmentController.ItemContainer, moduleSlot);
        Assert.That(target.ShipRuntime.IsCloaked, Is.False);
        Assert.That(target.ShipRuntime.AbilityCooldowns, Is.Empty);
        Assert.That(world.ItemStore.GetItem(device.Id).CooldownDeadlineTicks[0],
            Is.EqualTo(target.ShipRuntime.AuthoritativeTick + 360));
        Assert.That(visuals.Modulate.A, Is.EqualTo(1));
    }

    [Test]
    public void CloakKeepsTheHullInHitscanQueries()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        world.ApproveSpawn(2, PlayerStartupData.Create());
        var observer = world.Players[1].ControlledShip!;
        var target = world.Players[2].ControlledShip!;
        observer.GlobalPosition = new Vector2(10000, 10000);
        target.GlobalPosition = observer.GlobalPosition + Vector2.Right * 200;
        target.ShipRuntime.SetFaction(2);
        target.AdvanceResources(new SimulationStep(0));
        target.ForceUpdateTransform();
        using var ray = new HitscanQuery();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            // Godot bakes the authored polygon on the next physics frame.
            PhysicsServer2D.ShapeSetData(shape, 10f);
            PhysicsServer2D.BodySetMode(target.GetRid(), PhysicsServer2D.BodyMode.Static);
            PhysicsServer2D.BodyAddShape(target.GetRid(), shape);
            PhysicsServer2D.BodySetState(target.GetRid(), PhysicsServer2D.BodyState.Transform, target.GlobalTransform);
            target.ShipRuntime.StartCloak("cloak", 1, 40, 360, 1, null);
            Assert.That(target.ShipRuntime.IsCloaked, Is.True);
            ray.Prepare(world, observer, TargetCategories.Enemy);
            Assert.That(ray.Cast(observer.GlobalPosition, observer.GlobalPosition + Vector2.Right * 400).Target, Is.SameAs(target));
        }
        finally { PhysicsServer2D.FreeRid(shape); }
    }

    [Test]
    public void AcceptedLaserToggleBreaksCloakButStaleRequestsDoNot()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var player = world.Players[1];
        var ship = player.ControlledShip!;
        var equipment = ship.EquipmentController;
        var slot = equipment.FindSlot("tool_1");
        var laser = ItemFixture.Place(world.ItemStore, equipment.ItemContainer, slot, "mining_laser_mk1");
        AsteroidRuntimeTestData.InstallMiningTarget(world, ship.GlobalPosition + Vector2.Up * 220);
        ship.AdvanceResources(new SimulationStep(0));
        ship.ShipRuntime.StartCloak("cloak", 1, 40, 360, 1, null);
        using var tools = new ToolSimulation(world);
        ship.SelectedTools = ToolSelection.Mining;
        tools.QueueToggle(1, player.ControlGeneration, equipment.Revision - 1, slot, (long)laser.Id.Value, 1, 1);
        tools.PrepareEnergy(2, _ => true);
        Assert.That(ship.ShipRuntime.IsCloaked, Is.True);
        var changes = 0;
        ship.ShipRuntime.Changed += () => changes++;
        tools.QueueToggle(1, player.ControlGeneration, equipment.Revision, slot, (long)laser.Id.Value, 1, 1);
        tools.PrepareEnergy(3, _ => true);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(ship.ShipRuntime.IsCloaked, Is.False);
        Assert.That(ship.ShipRuntime.MiningActive, Is.True);
        Assert.That(ship.ShipRuntime.Deadline("cloak", 1), Is.EqualTo(363));
    }

    [Test]
    public void AgentsDropCloakedTargetsAndIgnoreRepeatedStationaryRadarPings()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var target = world.Players[1].ControlledShip!;
        var enemy = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        target.GlobalPosition = new Vector2(0, 200);
        enemy.GlobalRotation = Mathf.Pi / 2;
        target.AdvanceResources(new SimulationStep(0));
        enemy.Agent!.Step(world, abilities, 0);
        enemy.Agent.Step(world, abilities, 30);
        Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(1));
        Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.True);

        const long start = 31;
        target.ShipRuntime.StartCloak("cloak", start, 40, 360, 1, null);
        for (var i = 0; i < 3; i++)
        {
            var tick = start + i * CloakRadarSample.Interval;
            target.AdvanceResources(new SimulationStep(tick));
            Assert.That(target.CloakPing?.Position, Is.EqualTo(target.GlobalPosition));
            enemy.Agent.Step(world, abilities, tick);
            Assert.That(enemy.ShipInputState.FireMask, Is.Zero);
            Assert.That(enemy.ShipRuntime.ShieldProtectionAvailable, Is.False);
            Assert.That(enemy.ShipInputState.AimAngle, Is.Zero);
            Assert.That(enemy.ShipInputState.Direction.Rotated(enemy.GlobalRotation).X, Is.EqualTo(1).Within(.0001));
        }

        var reveal = start + 2 * CloakRadarSample.Interval + 1;
        target.ShipRuntime.Decloak(reveal);
        enemy.Agent.Step(world, abilities, reveal);
        Assert.That(enemy.ShipInputState.FireMask, Is.Zero);
        Assert.That(enemy.ShipRuntime.ResolveDamage(1).HealthDamage, Is.Positive);
        enemy.Agent.Step(world, abilities, reveal + 30);
        Assert.That(enemy.ShipInputState.FireMask, Is.EqualTo(1));
        Assert.That(enemy.ShipRuntime.ResolveDamage(1).ShieldDamage, Is.Positive);
    }
}
