using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.ToolSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ToolSimulationTests
{
    [Test]
    public void RepairHitsAlliesOnlyWhenUnshieldedAndFixtureSwitchKeepsCooldown()
    {
        var world = CreateWorld();
        using var tools = new ToolSimulation(world);
        using var weapons = new WeaponSimulation(world);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(2, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var target = world.Players[2].ControlledShip!;
            Equip(ship, "advanced_tool_fixture", "tool_fixture");
            Equip(ship, "repairing_laser_mk1", "tool_1");
            ship.EquipmentController.ApplyToolGroupDefinition(["tool_1"], []);
            ship.GlobalPosition = new(10000, 10000);
            PhysicsServer2D.ShapeSetData(shape, 10f);
            AddBody(body, shape, ship, ship.GlobalPosition + Vector2.Right * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(body, target.GetInstanceId());
            target.ShipRuntime.SetHealthCurrent(50);
            SetFixture(ship, FixtureKind.Tools);
            tools.PrepareEnergy(_ => true);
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
            SetFixture(ship, FixtureKind.Weapons);
            tools.PrepareEnergy(_ => true);
            Assert.That(ship.ShipRuntime.ToolEnergyConsumption, Is.Zero);
            tools.Step(32, _ => true);
            SetFixture(ship, FixtureKind.Tools);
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
    public void MiningStopsAtFirstShipAndReportsAsteroidIdentityWithoutDamage()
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
            Equip(ship, "advanced_tool_fixture", "tool_fixture");
            Equip(ship, "mining_laser_mk1", "tool_1");
            ship.GlobalPosition = new(10000, 10000);
            PhysicsServer2D.ShapeSetData(shape, 10f);
            AddBody(body, shape, ship, ship.GlobalPosition + Vector2.Right * 200);
            PhysicsServer2D.BodySetCollisionLayer(body, CollisionLayers.Asteroid);
            PhysicsServer2D.BodyAttachObjectInstanceId(body, asteroid.GetInstanceId());
            AddBody(blocker, shape, ship, ship.GlobalPosition + Vector2.Right * 100);
            PhysicsServer2D.BodyAttachObjectInstanceId(blocker, target.GetInstanceId());
            SetFixture(ship, FixtureKind.Tools);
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
            Assert.That(hits.Count, Is.EqualTo(1));
            Assert.That(hits[0].Asteroid, Is.EqualTo(27));
            Assert.That(hits[0].Sequence, Is.EqualTo(2));
            Assert.That(hits[0].Shooter, Is.EqualTo(ship.EntityId));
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

    private static void SetFixture(ShipController ship, FixtureKind fixture) =>
        ship.SetInput(new ShipInputState(Vector2.Zero, 0, false, false, false, false, 1, ship.EquipmentController.Revision)
        { ActiveFixture = fixture });

    private static void AddBody(Rid body, Rid shape, ShipController ship, Vector2 position)
    {
        PhysicsServer2D.BodySetMode(body, PhysicsServer2D.BodyMode.Static);
        PhysicsServer2D.BodyAddShape(body, shape);
        PhysicsServer2D.BodySetCollisionLayer(body, CollisionLayers.Player);
        PhysicsServer2D.BodySetState(body, PhysicsServer2D.BodyState.Transform, new Transform2D(0, position));
        PhysicsServer2D.BodySetSpace(body, ship.GetWorld2D().Space);
    }
}
