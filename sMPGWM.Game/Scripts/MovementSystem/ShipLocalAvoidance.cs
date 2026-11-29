using System;
using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.MovementSystem;

public static class ShipLocalAvoidance
{
    private const float SeparationDistance = 96;
    private const float LookAheadSeconds = .35f;

    public static Vector2 Steer(GameWorld world, ShipController ship, Vector2 desiredDirection)
    {
        var separation = Vector2.Zero;
        var position = ship.GlobalPosition;
        var velocity = ship.Velocity;
        var index = world.ShipNeighbours;
        var radius = SeparationDistance + (velocity.Length() + index.MaximumSpeed) * LookAheadSeconds;
        foreach (var entry in index.Query(position, radius))
        {
            var neighbour = entry.Ship;
            if (ReferenceEquals(ship, neighbour) || !neighbour.ShipRuntime.IsAlive) continue;
            var offset = entry.Position - position;
            if (Mathf.Abs(offset.X) > radius || Mathf.Abs(offset.Y) > radius) continue;
            separation += Repulsion(offset,
                entry.Velocity - velocity,
                string.CompareOrdinal(ship.EntityId, neighbour.EntityId) < 0);
        }
        return (desiredDirection + separation.LimitLength() * 2).LimitLength();
    }

    internal static Vector2 Repulsion(Vector2 offset, Vector2 relativeVelocity, bool first)
    {
        var speedSquared = relativeVelocity.LengthSquared();
        var closestTime = speedSquared > .01f
            ? Mathf.Clamp(-offset.Dot(relativeVelocity) / speedSquared, 0, LookAheadSeconds)
            : 0;
        var closest = offset + relativeVelocity * closestTime;
        var distanceSquared = closest.LengthSquared();
        if (distanceSquared >= SeparationDistance * SeparationDistance) return Vector2.Zero;
        var distance = Mathf.Sqrt(distanceSquared);
        var away = distance > .01f ? -closest / distance :
            offset.LengthSquared() > .01f ? offset.Orthogonal().Normalized() :
            first ? Vector2.Up : Vector2.Down;
        return away * (1 - distance / SeparationDistance);
    }
}
