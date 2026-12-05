using System.Diagnostics;
using System.Xml.Linq;
using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.MovementSystem;

// Real physics frames must run after the synchronous NUnit engine returns.
public static class ShipTeleportPhysicsTests
{
    public static async Task<XElement> Run()
    {
        var suite = new XElement("test-suite", new XAttribute("name", nameof(ShipTeleportPhysicsTests)));
        var cases = new (string Name, Func<Task> Run)[]
        {
            (nameof(TeleportResetsNativeHistoryWhileKeepingDestinationCollisionAndAreaMembership), TeleportResetsNativeHistoryWhileKeepingDestinationCollisionAndAreaMembership),
            (nameof(TeleportBeforeTreeEntryAndDeadShipReuseKeepNativePoseAndManagedVelocity), TeleportBeforeTreeEntryAndDeadShipReuseKeepNativePoseAndManagedVelocity)
        };
        var passed = 0;
        foreach (var test in cases)
        {
            var started = Stopwatch.GetTimestamp();
            var result = new XElement("test-case", new XAttribute("name", test.Name),
                new XAttribute("fullname", typeof(ShipTeleportPhysicsTests).FullName + "." + test.Name));
            try { await test.Run(); result.SetAttributeValue("result", "Passed"); passed++; }
            catch (Exception error)
            {
                result.SetAttributeValue("result", "Failed");
                result.Add(new XElement("failure", new XElement("message", error.ToString())));
            }
            result.SetAttributeValue("duration", Stopwatch.GetElapsedTime(started).TotalSeconds);
            suite.Add(result);
            await Frames();
        }
        suite.SetAttributeValue("passed", passed);
        suite.SetAttributeValue("failed", cases.Length - passed);
        suite.SetAttributeValue("result", passed == cases.Length ? "Passed" : "Failed");
        return suite;
    }

    private static async Task TeleportResetsNativeHistoryWhileKeepingDestinationCollisionAndAreaMembership()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var world = new GameWorld { AuthoritativeItems = true };
        tree.Root.GetNode("Tests").AddChild(world);
        try
        {
            var source = new Vector2(600000, 600000);
            var destination = new Vector2(-600000, -600000);
            var ship = world.SpawnEntity(new EntitySpawnRecord("native-teleport", "fighter", source, 0, Vector2.Zero));
            var oldArea = AddArea(world, source);
            var newArea = AddArea(world, destination);
            var wall = new StaticBody2D { Position = destination + Vector2.Right * 500, CollisionLayer = 16, CollisionMask = 0 };
            wall.AddChild(new CollisionShape2D { Shape = new RectangleShape2D { Size = new(128, 128) } });
            world.AddChild(wall);
            await Frames();
            Assert.That(oldArea.OverlapsBody(ship), Is.True);
            Assert.That(newArea.OverlapsBody(ship), Is.False);
            var rid = ship.GetRid();
            var shapeCount = PhysicsServer2D.BodyGetShapeCount(rid);
            var layer = ship.CollisionLayer;
            var mask = ship.CollisionMask;
            var revision = ship.DiscontinuityRevision;

            ship.Teleport(destination, 0, Vector2.Zero);

            AssertNativeTransform(ship);
            Assert.That(ship.DiscontinuityRevision, Is.EqualTo(revision + 1));
            Assert.That(ship.CollisionLayer, Is.EqualTo(layer));
            Assert.That(ship.CollisionMask, Is.EqualTo(mask));
            Assert.That(PhysicsServer2D.BodyGetShapeCount(rid), Is.EqualTo(shapeCount));
            await Frames();
            using var nativeVelocity = PhysicsServer2D.BodyGetState(rid, PhysicsServer2D.BodyState.LinearVelocity);
            Assert.That(nativeVelocity.AsVector2(), Is.EqualTo(Vector2.Zero), "Teleport distance must not become native kinematic velocity.");
            Assert.That(oldArea.OverlapsBody(ship), Is.False);
            Assert.That(newArea.OverlapsBody(ship), Is.True);
            using var hit = ship.MoveAndCollide(Vector2.Right * 600, true);
            Assert.That(hit, Is.Not.Null);
            Assert.That(hit!.GetCollider(), Is.SameAs(wall));
        }
        finally { world.Clear(); world.Free(); }
    }

    private static async Task TeleportBeforeTreeEntryAndDeadShipReuseKeepNativePoseAndManagedVelocity()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var ship = world.SpawnEntity(new EntitySpawnRecord("reused-native-ship", "fighter", Vector2.Zero, 0, Vector2.Zero));
            var velocity = new Vector2(7, -4);
            ship.Teleport(new(500000, 300000), .7f, velocity);
            AssertNativeTransform(ship);
            Assert.That(ship.Velocity, Is.EqualTo(velocity));
            tree.Root.GetNode("Tests").AddChild(world);
            await Frames();
            ship.ShipRuntime.ApplyDamage(1000000);
            Assert.That(ship.ShipRuntime.IsAlive, Is.False);
            ship.ResetForRespawn(new(-500000, -300000), -.4f);
            Assert.That(ship.ShipRuntime.IsAlive, Is.True);
            Assert.That(ship.Velocity, Is.EqualTo(Vector2.Zero));
            AssertNativeTransform(ship);
            await Frames();
            using var nativeVelocity = PhysicsServer2D.BodyGetState(ship.GetRid(), PhysicsServer2D.BodyState.LinearVelocity);
            Assert.That(nativeVelocity.AsVector2(), Is.EqualTo(Vector2.Zero));
        }
        finally { world.Clear(); world.Free(); }
    }

    private static void AssertNativeTransform(ShipController ship)
    {
        Assert.That(PhysicsServer2D.BodyGetMode(ship.GetRid()), Is.EqualTo(PhysicsServer2D.BodyMode.Kinematic));
        using var native = PhysicsServer2D.BodyGetState(ship.GetRid(), PhysicsServer2D.BodyState.Transform);
        Assert.That(native.AsTransform2D(), Is.EqualTo(ship.GlobalTransform));
    }

    private static Area2D AddArea(GameWorld world, Vector2 center)
    {
        var area = new Area2D { Position = center, CollisionLayer = 0, CollisionMask = 2, Monitoring = true, Monitorable = false };
        area.AddChild(new CollisionShape2D { Shape = new CircleShape2D { Radius = 128 } });
        world.AddChild(area);
        return area;
    }

    private static async Task Frames()
    {
        var tree = (SceneTree)Engine.GetMainLoop();
        for (var i = 0; i < 3; i++) await tree.ToSignal(tree, SceneTree.SignalName.PhysicsFrame);
        await tree.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }
}
