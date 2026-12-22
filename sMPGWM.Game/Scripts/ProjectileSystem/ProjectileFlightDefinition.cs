using System;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using static sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitionParser;

namespace sMPGWM.Scripts.ProjectileSystem;

public sealed record ProjectileFlightDefinition(double Speed, double MaxLifetimeMs,
    ProjectileCollision Collision, ProjectileExpiration ExpireWithoutImpact, ProjectileGuidance? Guidance)
{
    internal double DurationTicks => MaxLifetimeMs / 1000 * SimulationTiming.StepsPerSecond;
    internal bool IsValid
    {
        get
        {
            // Steering and restoration measure velocity using single-precision squared lengths.
            var speed = (float)Speed;
            return speed > 0 && speed * speed is > 0 and <= float.MaxValue &&
                DurationTicks is > 0 and < SnapshotEnvelope.MaxTick;
        }
    }

    internal static ProjectileFlightDefinition Parse(JToken row)
    {
        ProjectileGuidance? guidance = null;
        if (row["Guidance"] is { } tracking)
        {
            var rate = (float)Number(tracking, "TurnRateDegreesPerSecond");
            var angle = (float)Number(tracking, "BreakAngleDegrees");
            if (!float.IsFinite(rate) || rate <= 0 || angle <= 0 || angle > 180)
                throw new ArgumentException("Guidance requires a positive turn rate and a break angle in (0, 180].");
            guidance = new(rate, angle);
        }
        var flight = new ProjectileFlightDefinition(Number(row, "Speed"), Number(row, "MaxLifetimeMs"),
            RequireImplemented(row, nameof(Collision), ProjectileCollision.FirstTargetShipOrWorld),
            RequireImplemented(row, nameof(ExpireWithoutImpact), ProjectileExpiration.Discard), guidance);
        if (!flight.IsValid) throw new ArgumentException("Speed or MaxLifetimeMs exceeds the supported flight range.");
        return flight;
    }

    private static T RequireImplemented<T>(JToken row, string field, T supported) where T : struct, Enum
    {
        var value = Text(row, field);
        if (value != supported.ToString())
            throw new NotImplementedException(
                $"Projectile '{row["Id"]}' uses {field} '{value}'. Only '{supported}' is implemented.");
        return supported;
    }
}
