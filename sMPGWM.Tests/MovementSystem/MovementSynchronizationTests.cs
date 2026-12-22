using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests.MovementSystem;

public class MovementSynchronizationTests
{
    [TestCase(-.04f, ShipManeuver.Forward | ShipManeuver.TurnLeft)]
    [TestCase(0f, ShipManeuver.Forward)]
    [TestCase(.04f, ShipManeuver.Forward | ShipManeuver.TurnRight)]
    public void ForwardThrustIncludesYawAtEveryPowerLevel(float turn, ShipManeuver expected)
    {
        foreach (var state in new[] { FlightState.Accelerating, FlightState.FlyingMaxSpeed, FlightState.Afterburning })
            Assert.That(MovementPresentation.ResolveManeuver(state, Vector2.Right, turn), Is.EqualTo(expected));
    }

    [TestCase(-1, 0, ShipManeuver.Reverse)]
    [TestCase(0, -1, ShipManeuver.StrafeLeft)]
    [TestCase(0, 1, ShipManeuver.StrafeRight)]
    [TestCase(1, -1, ShipManeuver.Forward | ShipManeuver.StrafeLeft)]
    [TestCase(1, 1, ShipManeuver.Forward | ShipManeuver.StrafeRight)]
    [TestCase(-1, -1, ShipManeuver.Reverse | ShipManeuver.StrafeLeft)]
    [TestCase(-1, 1, ShipManeuver.Reverse | ShipManeuver.StrafeRight)]
    public void ReverseOrStrafeKeepsTheSameManeuverWhileTurning(int forward, int strafe, ShipManeuver expected)
    {
        var direction = new Vector2(forward, strafe).Normalized();
        foreach (var turn in new[] { -.04f, 0f, .04f })
        {
            Assert.That(MovementPresentation.ResolveManeuver(FlightState.Accelerating, direction, turn), Is.EqualTo(expected));
            Assert.That(MovementPresentation.ResolveManeuver(FlightState.FlyingMaxSpeed, direction, turn), Is.EqualTo(expected));
            if (forward > 0)
                Assert.That(MovementPresentation.ResolveManeuver(FlightState.Afterburning, direction, turn), Is.EqualTo(expected));
        }
    }

    [Test]
    public void InterpolationWrapsAnglesHoldsUnderrunsAndSnapsDiscontinuities()
    {
        var lower = new MovementSample(1, Guid.NewGuid().ToString("N"), 1, 0,
            Vector2.Zero, Mathf.DegToRad(179), Vector2.Zero, default, 0, FlightState.Accelerating);
        var upper = lower with { Position = new Vector2(10, 0), Rotation = Mathf.DegToRad(-179), FlightState = FlightState.Afterburning };
        var middle = MovementPresentation.Sample(2, lower, 6, upper, 4);
        Assert.That(middle.Position, Is.EqualTo(new Vector2(5, 0)));
        Assert.That(Math.Abs(Math.Abs(middle.Rotation) - Mathf.Pi), Is.LessThan(.001));
        Assert.That(middle.FlightState, Is.EqualTo(FlightState.Accelerating));
        Assert.That(MovementPresentation.Sample(2, lower, 6, upper, 50).Position, Is.EqualTo(upper.Position));
        Assert.That(MovementPresentation.Sample(2, lower, 6, upper, 6).FlightState, Is.EqualTo(FlightState.Afterburning));
        Assert.That(MovementPresentation.Sample(2, lower, 6, upper with { Revision = 1 }, 4).Position, Is.EqualTo(upper.Position));
    }
    private static ShipInputState Thrust => new(Vector2.Right, 0, true, true, false, true);

    [Test]
    public void AutomaticFireAlignmentSurvivesCommandsAndSnapshotsButRequiresAnArmedTrigger()
    {
        var codec = new MovementCodecFixture();
        var session = Guid.NewGuid();
        var input = Thrust with { AimAngle = 1.5f, FireMask = 2, AlignBeforeFire = true };
        var commands = codec.Commands(session, "fighter", 1, [new(1, input), new(2, input with { AlignBeforeFire = false })]);
        Assert.That(codec.ReadCommands(commands, out _, out _, out _, out var parsed), Is.True);
        Assert.That(parsed[0].Input, Is.EqualTo(input));
        Assert.That(parsed[1].Input.AlignBeforeFire, Is.False);
        Assert.That(MovementWire.Valid(input with { FireMask = 0 }), Is.False);
        Assert.That(MovementWire.Valid(input with { HasAim = false }), Is.False);
        var sample = new MovementSample(1, "fighter", 1, 0, Vector2.Zero, 0, Vector2.Zero, input, 1);
        var snapshot = codec.Snapshot(session, 1, [sample]);
        Assert.That(codec.ReadSnapshot(snapshot, out _, out _, out var samples), Is.True);
        Assert.That(samples[0].Input, Is.EqualTo(input));
        var queue = new CommandQueue();
        Assert.That(queue.Accept(parsed[0], 0), Is.True);
        Assert.That(queue.Consume(1), Is.EqualTo(input with { FireMask = 0, HasAim = false, AlignBeforeFire = false }));
        Assert.That(queue.Accept(parsed[1], 1), Is.True);
        Assert.That(queue.Consume(2).HasAim, Is.True, "Manual rotation remains independent of the trigger.");
    }

    [Test]
    public void QueueEnforcesDeadlinesDuplicatesBoundsAndRelease()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var q = new CommandQueue();
        Assert.That(q.Accept(new(10, Thrust), 10), Is.False);
        Assert.That(q.Accept(new(43, Thrust), 10), Is.False);
        Assert.That(q.Accept(new(11, Thrust), 10), Is.True);
        Assert.That(q.Accept(new(11, Thrust), 10), Is.True);
        Assert.That(q.Accept(new(11, default), 10), Is.False);
        Assert.That(q.Consume(11), Is.EqualTo(Thrust));
        for (int tick = 12; tick <= 17; tick++) Assert.That(q.Consume(tick), Is.EqualTo(Thrust));
        var released = q.Consume(18);
        Assert.That(released.Direction, Is.EqualTo(Vector2.Zero));
        Assert.That(released.HasAim || released.Afterburner || released.Brake, Is.False);
        Assert.That(released.AutomaticBraking, Is.True);
    }
    [Test]
    public void CommandsPreserveTransitionsAndRejectMalformedData()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var id = Guid.NewGuid(); var entity = Guid.NewGuid().ToString("N");
        var commands = new[] { new MovementCommand(20, Thrust), new MovementCommand(21, default) };
        var bytes = codec.Commands(id, entity, 3, commands);
        Assert.That(codec.ReadCommands(bytes, out var session, out var parsedEntity, out var generation, out var parsed), Is.True);
        Assert.That((session, parsedEntity, generation), Is.EqualTo((id, entity, 3L)));
        Assert.That(parsed, Is.EqualTo(commands));
        Assert.That(codec.ReadCommands(bytes[..^1], out _, out _, out _, out _), Is.False);
        bytes[^(1 + sizeof(long))] = 255;
        Assert.That(codec.ReadCommands(bytes, out _, out _, out _, out _), Is.False);
        Assert.That(MovementWire.Valid(Thrust with { AimAngle = float.NaN }), Is.False);
        Assert.That(MovementWire.Valid(Thrust with { Direction = new Vector2(2, 0) }), Is.False);
    }
    [Test]
    public void FullCapacitySnapshotFitsOneDatagramAndRejectsDuplicateIdentity()
    {
        var codec = new sMPGWM.Tests.MovementSystem.MovementCodecFixture();
        var session = Guid.NewGuid();
        var samples = Enumerable.Range(1, 10).Select(p => new MovementSample(p, Guid.NewGuid().ToString("N"), 1, 0,
            new Vector2(p, 2), 3, Vector2.One, Thrust, 10)).ToArray();
        var bytes = codec.Snapshot(session, 12, samples);
        Assert.That(bytes.Length, Is.LessThanOrEqualTo(MovementWire.MaxBaselineBytes));
        Assert.That(codec.ReadSnapshot(bytes, out var id, out var tick, out var parsed), Is.True);
        Assert.That(id, Is.EqualTo(session)); Assert.That(tick, Is.EqualTo(12)); Assert.That(parsed, Is.EqualTo(samples));
        samples[1] = samples[0];
        Assert.That(codec.ReadSnapshot(codec.Snapshot(session, 12, samples), out _, out _, out _), Is.False);
        Assert.That(codec.ReadSnapshot(bytes.Concat(new byte[1]).ToArray(), out _, out _, out _), Is.False);
    }
}
