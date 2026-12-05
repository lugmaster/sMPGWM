using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.MovementSystem;

[Category("Godot")]
public sealed class MovementDiscontinuityTests
{
    [TestCase("baseline")]
    [TestCase("revision")]
    [TestCase("generation")]
    [TestCase("empty_buffer")]
    public void RemoteDiscontinuitiesInstallNativePoseWhileOrdinarySamplesKeepContinuousMotion(string transition)
    {
        var world = CreateWorld();
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            PrepareNative(ship);
            var remote = new RemoteMovementPresentation();
            var sample = MovementStateAdapter.Capture(1, owner, 0) with { Position = new(600000, 600000) };
            remote.Apply(1, ship, 0, sample, true);
            sample = sample with { Position = new(-600000, -600000), Arrival = 1 };
            if (transition == "revision") sample = sample with { Revision = sample.Revision + 1 };
            if (transition == "generation") sample = sample with { Generation = sample.Generation + 1 };
            if (transition == "empty_buffer") remote.Remove(1);

            remote.Apply(1, ship, 1, sample, transition == "baseline");

            AssertNativePose(ship);
            var oldNative = NativeTransform(ship);
            sample = sample with { Position = sample.Position + Vector2.Right * 10, Arrival = 2 };
            remote.Apply(1, ship, 2, sample, false);
            Assert.That(ship.GlobalPosition, Is.EqualTo(sample.Position));
            Assert.That(NativeTransform(ship), Is.EqualTo(oldNative),
                "An ordinary sample must retain the previous native pose for continuous kinematic movement.");
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void LocalBaselineAndRollbackResetNativeHistoryWithoutDroppingUnacknowledgedCommands()
    {
        var world = CreateWorld();
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            var prediction = new LocalMovementPrediction();
            PrepareNative(ship);
            var baseline = MovementStateAdapter.Capture(1, owner, 0) with { Position = new(600000, 600000) };
            prediction.ApplyBaseline(0, baseline, ship);
            AssertNativePose(ship);
            prediction.Step(1, owner);
            var correction = MovementStateAdapter.Capture(1, owner, 1) with { Position = new(-600000, -600000) };
            prediction.Step(1, owner);
            prediction.Step(1, owner);

            Assert.That(prediction.Reconcile(1, owner, 1, correction), Is.True);

            AssertNativePose(ship);
            Assert.That(ship.GlobalPosition, Is.EqualTo(correction.Position));
            var commands = new MovementCommand[MovementWire.MaxCommands];
            Assert.That(prediction.CopyRecentCommands(commands), Is.EqualTo(2));
            Assert.That(commands[0].Tick, Is.EqualTo(2));
            Assert.That(commands[1].Tick, Is.EqualTo(3));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void ExistingEntityTopologyInstallationResetsNativePose()
    {
        var world = CreateWorld();
        try
        {
            var ship = world.SpawnEntity(new EntitySpawnRecord("topology-discontinuity", "fighter", new(600000, 600000), 0, Vector2.Zero));
            PrepareNative(ship);

            ship.ApplySpawnSyncState(new(ship.EntityId, "fighter", new(-600000, -600000), .5f, Vector2.Zero));

            AssertNativePose(ship);
        }
        finally { world.Clear(); world.Free(); }
    }

    private static GameWorld CreateWorld()
    {
        var world = new GameWorld();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        return world;
    }

    private static Transform2D NativeTransform(ShipController ship)
    {
        using var native = PhysicsServer2D.BodyGetState(ship.GetRid(), PhysicsServer2D.BodyState.Transform);
        return native.AsTransform2D();
    }

    private static void AssertNativePose(ShipController ship)
    {
        Assert.That(PhysicsServer2D.BodyGetMode(ship.GetRid()), Is.EqualTo(PhysicsServer2D.BodyMode.Kinematic));
        Assert.That(NativeTransform(ship), Is.EqualTo(ship.GlobalTransform));
    }

    private static void PrepareNative(ShipController ship)
    {
        // Consume Godot's first-transform shortcut before exercising a later discontinuity.
        ship.ForceUpdateTransform();
        PhysicsServer2D.BodySetState(ship.GetRid(), PhysicsServer2D.BodyState.Transform, ship.GlobalTransform);
    }
}
