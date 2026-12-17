using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;

namespace sMPGWM.Scripts.AbilitySystem;

internal static class ShipTargetPicker
{
    internal static ShipController? Pick(GameWorld world, Vector2 position, TargetLifeState lifeState = TargetLifeState.Alive)
    {
        ShipController? nearest = null;
        var distance = float.PositiveInfinity;
        foreach (var ship in world.Entities.Values)
        {
            if (ship.ShipRuntime.IsAlive != (lifeState == TargetLifeState.Alive) ||
                lifeState == TargetLifeState.RevivableWreck && ship.ControllingPlayer?.RespawnRequested == true ||
                !ship.ShipRuntime.IsVisibleTo(world.LocalParticipant?.ControlledShip?.ShipRuntime) || !Contains(ship, position)) continue;
            var candidateDistance = position.DistanceSquaredTo(ship.DisplayedPosition);
            if (candidateDistance < distance || candidateDistance == distance && string.CompareOrdinal(ship.EntityId, nearest?.EntityId) < 0)
            {
                nearest = ship;
                distance = candidateDistance;
            }
        }
        return nearest;
    }

    internal static bool Contains(ShipController ship, Vector2 position)
    {
        if (ship.GetNodeOrNull<CollisionPolygon2D>("CollisionPolygon2D") is not { } collision ||
            collision.Disabled && ship.ShipRuntime.IsAlive) return false;
        var visuals = ship.GetNode<Node2D>("ShipVisuals");
        var transform = visuals.GlobalTransform * ship.GlobalTransform.AffineInverse() * collision.GlobalTransform;
        return Geometry2D.IsPointInPolygon(transform.AffineInverse() * position, collision.Polygon);
    }
}
