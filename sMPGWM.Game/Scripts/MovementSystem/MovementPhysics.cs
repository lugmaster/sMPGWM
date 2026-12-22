using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.MovementSystem;

public static class MovementPhysics
{
    internal const int CruiseExitTicks = SimulationTiming.StepsPerSecond / 5;
    internal const float AimTolerance = .001f;
    private const float ThrustDeadzoneSquared = .01f;
    private const float VelocityStopperSq = 5000f;
    private const float BaseFriction = 0.05f;
    private const float DragSpeedCoefficient = 0.005f;

    private static float BrakeRate(float speed) => BaseFriction + DragSpeedCoefficient * speed;

    internal static (bool Thrusting, bool Afterburning) ResolveThrust(in ShipInputState input, bool canAfterburn)
    {
        var thrusting = !input.Brake && input.Direction.LengthSquared() > ThrustDeadzoneSquared;
        return (thrusting, thrusting && canAfterburn && input.Afterburner && input.Direction.X > 0);
    }

    internal static FlightState UnpoweredState(Vector2 velocity) =>
        velocity.IsZeroApprox() ? FlightState.Idle : FlightState.Floating;

    internal static (FlightState State, byte BelowMaxSpeedTicks) AdvanceFlightState(
        FlightState previous, byte belowMaxSpeedTicks, (bool Thrusting, bool Afterburning) thrust,
        Vector2 velocity, float maxSpeed)
    {
        if (thrust.Afterburning) return (FlightState.Afterburning, 0);
        if (!thrust.Thrusting) return (UnpoweredState(velocity), 0);

        // The movement step approaches top speed asymptotically. Ignore brief dips during turns.
        var speedSquared = velocity.LengthSquared();
        var capSquared = maxSpeed * maxSpeed;
        if (maxSpeed > 0 && speedSquared >= capSquared * .97f * .97f)
            return (FlightState.FlyingMaxSpeed, 0);
        if (previous == FlightState.FlyingMaxSpeed && maxSpeed > 0)
        {
            if (speedSquared >= capSquared * .85f * .85f) return (FlightState.FlyingMaxSpeed, 0);
            if (++belowMaxSpeedTicks < CruiseExitTicks) return (FlightState.FlyingMaxSpeed, belowMaxSpeedTicks);
        }
        return (FlightState.Accelerating, 0);
    }

    public static float RotationStep(
        float currentRotation,
        float targetRotationAngle,
        float rotationSpeedPerSecond,
        float delta,
        float angleEpsilon = AimTolerance)
    {
        var rotationSpeedPerFrame = rotationSpeedPerSecond * delta;

        var signedDeltaAngle = Mathf.AngleDifference(currentRotation, targetRotationAngle);

        var absDeltaAngle = Mathf.Abs(signedDeltaAngle);
        if (absDeltaAngle <= angleEpsilon)
            return currentRotation;

        var step = Mathf.Min(rotationSpeedPerFrame, absDeltaAngle);
        var signedStep = Mathf.Sign(signedDeltaAngle) * step;
        return currentRotation + signedStep;
    }

    public static Vector2 MovementStep(
        Vector2 currentVelocity,
        Vector2 inputDirection,
        Vector2 basisX,
        Vector2 basisY,
        float currentAcceleration,
        float maxSpeed,
        float brakingFactor,
        float delta,
        bool enableFriction,
        bool powered = true
    )
    {
        var velocity = currentVelocity;
        if (!powered) return velocity;
        var accelerationDelta = currentAcceleration * delta;
        var maxSpeedSquared = maxSpeed * maxSpeed;

        var hasInput = inputDirection.LengthSquared() > ThrustDeadzoneSquared;

        float currentSpeedSquared;
        float currentSpeed;
        var speedComputed = false;

        if (hasInput)
        {
            var targetVelocity =
                (basisX * inputDirection.X + basisY * inputDirection.Y) * maxSpeed;

            velocity += (targetVelocity - velocity) * accelerationDelta;

            currentSpeedSquared = velocity.LengthSquared();
            speedComputed = true;
        }
        else
        {
            currentSpeedSquared = velocity.LengthSquared();

            if (currentSpeedSquared <= VelocityStopperSq)
                return Vector2.Zero;

            var startedAboveMaxSpeed = currentSpeedSquared > maxSpeedSquared;

            if (enableFriction || startedAboveMaxSpeed)
            {
                currentSpeed = Mathf.Sqrt(currentSpeedSquared);
                var deceleration = BrakeRate(currentSpeed) * brakingFactor * delta;

                if (deceleration >= 1f)
                    return Vector2.Zero;

                velocity *= (1f - deceleration);

                currentSpeedSquared = velocity.LengthSquared();
                speedComputed = true;
            }
        }

        if (!speedComputed)
            currentSpeedSquared = velocity.LengthSquared();

        if (currentSpeedSquared > maxSpeedSquared)
        {
            currentSpeed = Mathf.Sqrt(currentSpeedSquared);
            var direction = velocity / currentSpeed;
            velocity = velocity.MoveToward(direction * maxSpeed, accelerationDelta);
        }

        return velocity;
    }
    
    public static float ComputeBrakeDistance(float speed, float brakingFactor)
    {
        var stopperSpeed = Mathf.Sqrt(VelocityStopperSq);
        if (speed <= stopperSpeed) return 0f;
        return Mathf.Log(BrakeRate(speed) / BrakeRate(stopperSpeed)) / (DragSpeedCoefficient * brakingFactor);
    }

    public static float ComputeBrakeTime(float speed, float friction, float drag, float stopperSpeed)
    {
        if (speed <= stopperSpeed) return 0f;
        if (friction <= 0f && drag <= 0f) return float.PositiveInfinity;
        if (friction <= 0f) return stopperSpeed <= 0f ? float.PositiveInfinity : (1f / stopperSpeed - 1f / speed) / drag;
        if (drag > 0f) return (1f / friction) * Mathf.Log( (speed * (friction + drag * stopperSpeed)) /
                                                (stopperSpeed * (friction + drag * speed)) );
        // drag == 0
        return (1f / friction) * Mathf.Log(speed / stopperSpeed);
    }

}

