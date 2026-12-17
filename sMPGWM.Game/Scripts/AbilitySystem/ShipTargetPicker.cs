using Godot;
using sMPGWM.Scripts.ShipSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;

namespace sMPGWM.Scripts.AbilitySystem;

internal static class ShipTargetPicker
{
    internal static ShipController? Pick(GameWorld world, Vector2 position, TargetLifeState preferred = TargetLifeState.Alive)
    {
        ShipController? nearest = null;
        var observer = world.LocalParticipant?.ControlledShip?.ShipRuntime;
        var preferredFound = false;
        var distance = float.PositiveInfinity;
        foreach (var ship in world.Ships)
        {
            if (!ship.ShipRuntime.IsVisibleTo(observer) || !Contains(ship, position)) continue;
            // Keep an ineligible hull hoverable for feedback, but prefer a matching ship where hulls overlap.
            var matches = preferred == TargetLifeState.Alive ? ship.ShipRuntime.IsAlive :
                !ship.ShipRuntime.IsAlive && ship.ControllingPlayer?.RespawnRequested != true;
            if (preferredFound && !matches) continue;
            var candidateDistance = position.DistanceSquaredTo(ship.DisplayedPosition);
            if (matches != preferredFound || candidateDistance < distance ||
                candidateDistance == distance && string.CompareOrdinal(ship.EntityId, nearest?.EntityId) < 0)
            {
                nearest = ship;
                distance = candidateDistance;
                preferredFound = matches;
            }
        }
        return nearest;
    }

    internal static bool Contains(ShipController ship, Vector2 position)
    {
        if (!ship.IsVisibleInTree() || ship.IsQueuedForDeletion()) return false;
        var collision = ship.CollisionPolygon;
        var transform = ship.ShipPresentation.Visuals.GlobalTransform * collision.Transform;
        var assets = ShipPreparation.Get(ship.Definition.Presentation);
        // The sum of squared axis lengths bounds the stretch even with skew or nonuniform scale.
        var scaleSquared = transform.X.LengthSquared() + transform.Y.LengthSquared();
        if (position.DistanceSquaredTo(transform.Origin) > assets.ColliderRadiusSquared * scaleSquared) return false;
        if (collision.Disabled && ship.ShipRuntime.IsAlive) return false;
        var local = transform.AffineInverse() * position;
        return assets.ColliderBounds.HasPoint(local) && Geometry2D.IsPointInPolygon(local, assets.Collider);
    }
}
