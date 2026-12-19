using System;
using Godot;

namespace sMPGWM.Scripts.MovementSystem;

public static class MovementPresentation
{
    internal static ShipManeuver ResolveManeuver(FlightState state, Vector2 direction, float turnDelta)
    {
        if (state is FlightState.Idle or FlightState.Floating) direction = Vector2.Zero;
        var maneuver = ShipManeuver.None;
        if (direction.X > 0) maneuver |= ShipManeuver.Forward;
        if (direction.X < 0) maneuver |= ShipManeuver.Reverse;
        if (direction.Y < 0) maneuver |= ShipManeuver.StrafeLeft;
        if (direction.Y > 0) maneuver |= ShipManeuver.StrafeRight;
        if ((maneuver is ShipManeuver.None or ShipManeuver.Forward) && !Mathf.IsZeroApprox(turnDelta))
            maneuver |= turnDelta < 0 ? ShipManeuver.TurnLeft : ShipManeuver.TurnRight;
        return maneuver;
    }

    public static MovementSample Sample(long lowerTick, MovementSample lower, long upperTick, MovementSample upper, double cursor)
    {
        if (upperTick <= lowerTick || lower.Entity != upper.Entity ||
            lower.Generation != upper.Generation || lower.Revision != upper.Revision) return upper;
        float weight = (float)Math.Clamp((cursor - lowerTick) / (upperTick - lowerTick), 0, 1);
        var discrete = weight >= 1 ? upper : lower;
        return discrete with
        {
            Position = lower.Position.Lerp(upper.Position, weight),
            Rotation = Mathf.LerpAngle(lower.Rotation, upper.Rotation, weight)
        };
    }
}
