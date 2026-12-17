using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.AbilitySystem;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ToolSimulationTests
{
    [TestCase(TargetCategories.Self, 2, true, 53, 50)]
    [TestCase(TargetCategories.Allied, 2, true, 50, 50)]
    [TestCase(TargetCategories.Neutral, 0, true, 50, 53)]
    [TestCase(TargetCategories.Self | TargetCategories.Enemy, 2, true, 50, 53)]
    [TestCase(TargetCategories.Self | TargetCategories.Enemy, 2, false, 53, 50)]
    public void RepairLaserRespectsItsOwnCategories(TargetCategories targets, int faction, bool inBeam,
        int expectedSelf, int expectedOther)
    {
        var world = CreateWorld();
        using var tools = new ToolSimulation(world);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            target.ShipRuntime.SetFaction(faction);
            Equip(ship, "repairing_laser_mk1", "tool_2");
            var container = ship.EquipmentController.ItemContainer;
            var slots = (ItemEntity?[])container.Entities.Clone();
            var index = ship.EquipmentController.FindSlot("tool_2");
            var item = slots[index]!;
            var definition = (RepairingLaserItemDefinition)item.ItemDefinition;
            slots[index] = new ItemEntity(item.Id, definition with { Targets = targets }, 1);
            Assert.That(world.ItemStore.Confirm([new(container, slots, container.Revision + 1)]), Is.True);
            ship.GlobalPosition = new(10000, 10000);
            if (inBeam)
            {
                PhysicsServer2D.ShapeSetData(shape, 10f);
                AddBody(body, shape, ship, ship.GlobalPosition + Vector2.Right * 100);
                PhysicsServer2D.BodyAttachObjectInstanceId(body, target.GetInstanceId());
            }
            ship.ShipRuntime.SetShieldCurrent(0);
            ship.ShipRuntime.SetHealthCurrent(50);
            target.ShipRuntime.SetShieldCurrent(0);
            target.ShipRuntime.SetHealthCurrent(50);
            Toggle(ship, tools, "tool_2");
            tools.Step(1, _ => true);
            Assert.That(ship.ShipRuntime.Health.Current, Is.EqualTo(expectedSelf));
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(expectedOther));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body);
            PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void RepairHitsAlliesOnlyWhenUnshieldedAndTogglingKeepsCooldown()
    {
        var world = CreateWorld();
        using var tools = new ToolSimulation(world);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            Equip(ship, "repairing_laser_mk1", "tool_2");
            ship.GlobalPosition = new(10000, 10000);
            PhysicsServer2D.ShapeSetData(shape, 10f);
            AddBody(body, shape, ship, ship.GlobalPosition + Vector2.Right * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(body, target.GetInstanceId());
            target.ShipRuntime.SetHealthCurrent(50);
            Toggle(ship, tools, "tool_2");
            Assert.That(ship.ShipRuntime.ToolEnergyConsumption, Is.EqualTo(2));
            var pulses = new List<ToolPulse>();
            tools.Accepted = pulses.Add;
            tools.Step(1, _ => true);
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(50));
            Assert.That(pulses.Count, Is.EqualTo(1));
            Assert.That(pulses[0].Kind, Is.EqualTo(ToolKind.Repairing));
            Assert.That(pulses[0].DurationTicks, Is.EqualTo(30));
            target.ShipRuntime.SetShieldCurrent(0);
            tools.Step(31, _ => true);
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(53));
            var session = Guid.NewGuid();
            weapons.Session = () => session;
            weapons.EntityIndex = _ => 1;
            weapons.Step(32, _ => true);
            Assert.That(weapons.AcceptedCount, Is.Zero);
            Toggle(ship, tools, "tool_2");
            Assert.That(ship.ShipRuntime.ToolEnergyConsumption, Is.Zero);
            tools.Step(32, _ => true);
            Toggle(ship, tools, "tool_2");
            tools.Step(33, _ => true);
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(53));
            tools.Step(61, _ => true);
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(56));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body);
            PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void MiningStopsAtFirstShipAndRejectsAnUnregisteredAsteroid()
    {
        var world = CreateWorld();
        using var tools = new ToolSimulation(world);
        var asteroid = new AsteroidBody { AsteroidInstanceId = 27 };
        var body = PhysicsServer2D.BodyCreate();
        var blocker = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.AddChild(asteroid);
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            Equip(ship, "mining_laser_mk1", "tool_1");
            ship.GlobalPosition = new(10000, 10000);
            PhysicsServer2D.ShapeSetData(shape, 10f);
            AddBody(body, shape, ship, ship.GlobalPosition + Vector2.Right * 200);
            PhysicsServer2D.BodySetCollisionLayer(body, CollisionLayers.Asteroid);
            PhysicsServer2D.BodyAttachObjectInstanceId(body, asteroid.GetInstanceId());
            AddBody(blocker, shape, ship, ship.GlobalPosition + Vector2.Right * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(blocker, target.GetInstanceId());
            Toggle(ship, tools, "tool_1");
            var hits = new List<MiningHit>();
            tools.MiningHit = hits.Add;
            var pulses = new List<ToolPulse>();
            tools.Accepted = pulses.Add;
            var health = target.ShipRuntime.Health.Current;
            var shield = target.ShipRuntime.Shield.Current;
            tools.Step(1, _ => true);
            Assert.That(hits, Is.Empty);
            Assert.That(pulses.Count, Is.EqualTo(1));
            Assert.That(pulses[0].Kind, Is.EqualTo(ToolKind.Mining));
            Assert.That(pulses[0].Endpoint.X, Is.EqualTo(ship.GlobalPosition.X + 90).Within(.01));
            Assert.That(target.ShipRuntime.Health.Current, Is.EqualTo(health));
            Assert.That(target.ShipRuntime.Shield.Current, Is.EqualTo(shield));
            PhysicsServer2D.BodySetCollisionLayer(blocker, 0);
            tools.Step(31, _ => true);
            Assert.That(hits, Is.Empty, "An unregistered collider cannot produce an authoritative mining identity.");
            Assert.That(pulses[1].Endpoint.X, Is.EqualTo(ship.GlobalPosition.X + 190).Within(.01));
            PhysicsServer2D.BodySetCollisionLayer(body, 0);
            tools.Step(61, _ => true);
            Assert.That(pulses.Count, Is.EqualTo(3));
            Assert.That(pulses[2].Endpoint.X, Is.GreaterThan(ship.GlobalPosition.X + 200));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body);
            PhysicsServer2D.FreeRid(blocker);
            PhysicsServer2D.FreeRid(shape);
            world.Clear(); world.Free();
        }
    }

    [Test]
    public void LasersRunIndependentlyDuringWeaponFireAndStopOnRemovalOrControlLoss()
    {
        var world = CreateWorld();
        using var tools = new ToolSimulation(world);
        using var weaponsAbilities = new AbilityRuntime(GameplayDefinitions.Current);
        using var weapons = new WeaponSimulation(world, weaponsAbilities);
        try
        {
            var ship = world.Players[1].ControlledShip!;
            Equip(ship, "mining_laser_mk1", "tool_1");
            Equip(ship, "repairing_laser_mk1", "tool_2");
            var runtime = ship.ShipRuntime;
            var passive = runtime.EnergyConsumption;
            var equipment = ship.EquipmentController;
            var miningSlot = equipment.FindSlot("tool_1");
            var id = (long)equipment.EquipmentSnapshot.Slots[miningSlot]!.Id.Value;
            tools.QueueToggle(1, ship.ControllingPlayer!.ControlGeneration, equipment.Revision, miningSlot, id);
            tools.PrepareEnergy(1, _ => true);
            Assert.That(runtime.MiningActive, Is.False);
            ship.SelectedTools = ToolSelection.Both;
            tools.QueueToggle(1, ship.ControllingPlayer!.ControlGeneration, equipment.Revision - 1, miningSlot, id);
            tools.PrepareEnergy(1, _ => true);
            Assert.That(runtime.MiningActive, Is.False);
            Toggle(ship, tools, "tool_1");
            Toggle(ship, tools, "tool_2");
            Assert.That(runtime.EnergyConsumption, Is.EqualTo(passive + 4));
            var pulses = new List<ToolPulse>();
            tools.Accepted = pulses.Add;
            ship.SetInput(new ShipInputState(Vector2.Zero, 0, false, false, false, false, 1, equipment.Revision));
            var session = Guid.NewGuid();
            weapons.Session = () => session;
            weapons.EntityIndex = _ => 1;
            weapons.Step(2, _ => true);
            tools.Step(2, _ => true);
            Assert.That(weapons.AcceptedCount, Is.GreaterThan(0));
            Assert.That(pulses, Has.Count.EqualTo(2));
            EquipmentTransitions.Remove(ship, "tool_1");
            Assert.That(runtime.MiningActive, Is.False);
            Assert.That(runtime.RepairActive, Is.True);
            Assert.That(runtime.ToolEnergyConsumption, Is.EqualTo(2));
            ship.SelectedTools = ToolSelection.None;
            tools.PrepareEnergy(3, _ => true);
            Assert.That(runtime.RepairActive, Is.False);
            Toggle(ship, tools, "tool_2");
            tools.PrepareEnergy(4, _ => false);
            Assert.That(runtime.RepairActive, Is.False);
            Assert.That(runtime.ToolEnergyConsumption, Is.Zero);
        }
        finally { world.Clear(); world.Free(); }
    }

    private static GameWorld CreateWorld()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new DevelopmentLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        world.ApproveSpawn(1, PlayerStartupData.Create());
        return world;
    }

    private static void Equip(ShipController ship, string id, string slot)
    {
        var inventory = ship.InventoryController;
        for (var i = 0; i < inventory.InventorySnapshot.Slots.Count; i++)
        {
            if (inventory.InventorySnapshot.Slots[i]?.DefinitionId != id) continue;
            EquipmentTransitions.Install(ship, slot, i);
            return;
        }
        throw new AssertionException("Missing development tool " + id);
    }

    private static void Toggle(ShipController ship, ToolSimulation tools, string key)
    {
        ship.SelectedTools = ToolSelection.Both;
        var slot = ship.EquipmentController.FindSlot(key);
        var item = ship.EquipmentController.EquipmentSnapshot.Slots[slot]!;
        Assert.That(tools.QueueToggle(1, ship.ControllingPlayer!.ControlGeneration, ship.EquipmentController.Revision,
            slot, (long)item.Id.Value), Is.True);
        tools.PrepareEnergy(ship.ShipRuntime.AuthoritativeTick, _ => true);
    }

    private static void AddBody(Rid body, Rid shape, ShipController ship, Vector2 position)
    {
        PhysicsServer2D.BodySetMode(body, PhysicsServer2D.BodyMode.Static);
        PhysicsServer2D.BodyAddShape(body, shape);
        PhysicsServer2D.BodySetCollisionLayer(body, CollisionLayers.Player);
        PhysicsServer2D.BodySetState(body, PhysicsServer2D.BodyState.Transform, new Transform2D(0, position));
        PhysicsServer2D.BodySetSpace(body, ship.GetWorld2D().Space);
    }
}
