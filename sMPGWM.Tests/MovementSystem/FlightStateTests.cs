using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.MovementSystem;

[Category("Godot")]
public sealed class FlightStateTests
{
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(-1)]
    public void ForwardBoostWorksAtAnySpeedWithOrWithoutStrafing(int strafe)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = context.GameWorld.Players[1].ControlledShip!;
        ship.Teleport(new(10000, 10000), 0, Vector2.Zero);
        var axis = new Vector2(1, strafe).Normalized();
        var thrust = new ShipInputState(axis, 0, false, false, false, false);
        var boost = thrust with { Afterburner = true };
        var boostOnly = boost with { Direction = Vector2.Zero };
        var cap = ship.MovementConfiguration.Speed;

        void Step(ShipInputState input, FlightState expected)
        {
            ship.SetInput(input);
            ship.Simulate(SimulationTiming.DeltaSeconds);
            Assert.That(ship.FlightState, Is.EqualTo(expected));
        }

        Step(boostOnly, FlightState.Idle);
        Step(boost, FlightState.Afterburning);
        Step(thrust, FlightState.Accelerating);
        ship.Velocity = axis * cap;
        Step(thrust, FlightState.FlyingMaxSpeed);
        Step(boost, FlightState.Afterburning);
        Assert.That(ship.Velocity.Length(), Is.GreaterThan(cap));
        Step(thrust, FlightState.FlyingMaxSpeed);
        ship.Velocity = axis * ship.MovementConfiguration.AfterBurnerSpeed;
        Step(boost, FlightState.Afterburning);
        Step(boostOnly, FlightState.Floating);
        Assert.That(ship.Velocity.Length(), Is.LessThan(ship.MovementConfiguration.AfterBurnerSpeed));
        Step(boost with { Brake = true }, FlightState.Floating);
        ship.InstallMovementConfiguration(ship.MovementConfigurationRevision + 1,
            ship.MovementConfiguration with { OperatingPermission = false });
        Step(boost, FlightState.Floating);
        ship.Velocity = Vector2.Zero;
        Step(boost, FlightState.Idle);
    }

    [TestCase(-1, 0)]
    [TestCase(-1, -1)]
    [TestCase(-1, 1)]
    [TestCase(0, -1)]
    [TestCase(0, 1)]
    public void ReverseAndStrafeIgnoreBoostAndKeepNormalTopSpeed(int forward, int strafe)
    {
        using var context = new TestWorldContext(new DevelopmentLoadout());
        context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
        var ship = context.GameWorld.Players[1].ControlledShip!;
        var axis = new Vector2(forward, strafe).Normalized();
        ship.Teleport(new(10000, 10000), 0, Vector2.Zero);
        ship.SetInput(new ShipInputState { Direction = axis, Afterburner = true });
        ship.Simulate(SimulationTiming.DeltaSeconds);
        Assert.That(ship.FlightState, Is.EqualTo(FlightState.Accelerating));
        var cap = ship.MovementConfiguration.Speed;
        ship.Velocity = axis * cap;
        ship.Simulate(SimulationTiming.DeltaSeconds);
        Assert.That(ship.FlightState, Is.EqualTo(FlightState.FlyingMaxSpeed));
        Assert.That(ship.Velocity.Length(), Is.EqualTo(cap).Within(.001f));
    }

    [Test]
    public void MaxSpeedRequiresTwelveConsecutiveSlowPhysicsStepsToExit()
    {
        var state = FlightState.Idle;
        byte ticks = 0;
        var thrust = MovementPhysics.ResolveThrust(new(Vector2.Right, 0, false, false, false, false), true);
        void Step(float speed, FlightState expected)
        {
            (state, ticks) = MovementPhysics.AdvanceFlightState(state, ticks, thrust, Vector2.Right * speed, 100);
            Assert.That(state, Is.EqualTo(expected));
        }

        Step(96, FlightState.Accelerating);
        Step(97, FlightState.FlyingMaxSpeed);
        Step(70, FlightState.FlyingMaxSpeed);
        Step(85, FlightState.FlyingMaxSpeed);
        Assert.That(ticks, Is.Zero);
        for (var i = 0; i < 11; i++) Step(70, FlightState.FlyingMaxSpeed);
        Step(70, FlightState.Accelerating);
        Assert.That(ticks, Is.Zero);
    }
}
