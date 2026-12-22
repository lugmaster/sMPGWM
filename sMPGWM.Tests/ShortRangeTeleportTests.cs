using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ShortRangeTeleportTests
{
    [Test]
    public void StationaryJumpPreviewRechecksObstaclesAtTheEdgeOfTheRotatedHull()
    {
        using var context = new TestWorldContext(new StartLoadout());
        var world = context.GameWorld;
        world.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = world.Players[1].ControlledShip!;
        ship.Teleport(new(10000, 10000), .5f, Vector2.Zero);
        var destination = ship.GlobalPosition + Vector2.Right * 200;
        var data = GameplayDefinitions.Current;
        Assert.That(data.AbilityDefinitions.TryGetPlan("shortRangeTeleport", out var plan), Is.True);
        var overlay = new AbilityTargetOverlay(world, ship, new(data, plan, null, 0));
        world.AddChild(overlay);
        var obstacle = new StaticBody2D { CollisionLayer = CollisionLayers.Asteroid, CollisionMask = 0 };
        obstacle.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 4 } });
        world.AddChild(obstacle);

        Assert.That(overlay.UpdatePointer(null, destination, 0), Is.EqualTo(CursorKind.LightBlueCrosshair));
        obstacle.GlobalPosition = destination + Vector2.Right.Rotated(ship.GlobalRotation) * 12;
        obstacle.ForceUpdateTransform();
        Assert.That(overlay.UpdatePointer(null, destination, 1), Is.EqualTo(CursorKind.LightBlueCrosshair));
        Assert.That(TeleportPlacement.Validate(world, ship, destination, 450), Is.EqualTo(AbilityActivationResult.DestinationBlocked));
        Assert.That(overlay.UpdatePointer(null, destination, 2), Is.EqualTo(CursorKind.Disabled));
        Assert.That(overlay.UpdatePointer(null, destination + Vector2.Up * 150, 3), Is.EqualTo(CursorKind.LightBlueCrosshair));
        Assert.That(overlay.UpdatePointer(null, destination, 3), Is.EqualTo(CursorKind.Disabled));
        obstacle.GlobalPosition = Vector2.Zero;
        obstacle.ForceUpdateTransform();
        Assert.That(overlay.UpdatePointer(null, destination, 5), Is.EqualTo(CursorKind.LightBlueCrosshair));
    }

    [Test]
    public void JumpChecksTheFullHullAtTheDestinationAndCanCrossAnObstacle()
    {
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        var body = PhysicsServer2D.BodyCreate();
        var shape = PhysicsServer2D.CircleShapeCreate();
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var ship = world.Players[1].ControlledShip!;
            var equipment = ship.EquipmentController;
            var item = ItemFixture.Place(world.ItemStore, equipment.ItemContainer,
                equipment.FindSlot("hightech_slot_1"), "short_range_teleporter");
            var source = AbilitySource.Equipment("hightech_slot_1", (long)item.Id.Value);
            ship.AbilitySelection.Replace([new("shortRangeTeleport", source.Kind, source.Key)]);
            var runtime = ship.ShipRuntime;
            runtime.CommitConfiguration(0);
            for (var tick = 1; tick <= 100; tick++) runtime.AdvanceResources(tick);

            var origin = new Vector2(10000, 10000);
            var velocity = new Vector2(65, -12);
            ship.Teleport(origin, .5f, velocity);
            var revision = ship.DiscontinuityRevision;
            var obstacle = origin + Vector2.Right * 200;
            PhysicsServer2D.BodySetMode(body, PhysicsServer2D.BodyMode.Static);
            PhysicsServer2D.BodySetCollisionLayer(body, CollisionLayers.Structure);
            PhysicsServer2D.ShapeSetData(shape, 4f);
            PhysicsServer2D.BodyAddShape(body, shape);
            PhysicsServer2D.BodySetState(body, PhysicsServer2D.BodyState.Transform, new Transform2D(0, obstacle));
            PhysicsServer2D.BodySetSpace(body, ship.GetWorld2D().Space);

            AbilityActivationResult Jump(Vector2 point) =>
                ship.RequestAbility(abilities, "shortRangeTeleport", source, ship, 101, world, point);

            Assert.That(Jump(origin + Vector2.Right * 451), Is.EqualTo(AbilityActivationResult.OutOfRange));
            Assert.That(Jump(obstacle - Vector2.Right.Rotated(.5f) * 12), Is.EqualTo(AbilityActivationResult.DestinationBlocked));
            Assert.That(ship.GlobalPosition, Is.EqualTo(origin));
            Assert.That(runtime.Energy.Current, Is.EqualTo(100));
            Assert.That(runtime.AbilityCooldowns, Is.Empty);
            var destination = origin + Vector2.Right * 450;
            Assert.That(Jump(destination), Is.EqualTo(AbilityActivationResult.Accepted));
            Assert.That(ship.GlobalPosition, Is.EqualTo(destination));
            Assert.That(ship.GlobalRotation, Is.EqualTo(.5f).Within(.0001f));
            Assert.That(ship.Velocity, Is.EqualTo(velocity));
            Assert.That(ship.DiscontinuityRevision, Is.EqualTo(revision + 1));
            Assert.That(runtime.Energy.Current, Is.EqualTo(65));
            Assert.That(Jump(origin), Is.EqualTo(AbilityActivationResult.OnCooldown));
            Assert.That(runtime.Energy.Current, Is.EqualTo(65));
        }
        finally
        {
            PhysicsServer2D.FreeRid(body);
            PhysicsServer2D.FreeRid(shape);
            world.Clear();
            world.Free();
        }
    }
}
