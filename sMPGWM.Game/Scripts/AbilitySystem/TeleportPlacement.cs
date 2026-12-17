using Godot;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.AbilitySystem;

internal static class TeleportPlacement
{
    internal static AbilityActivationResult Validate(GameWorld world, ShipController ship, Vector2 destination, double range)
    {
        if (!destination.IsFinite() || ship.GlobalPosition.DistanceSquaredTo(destination) > range * range)
            return AbilityActivationResult.OutOfRange;
        if (destination == ship.GlobalPosition || !ship.IsInsideTree() || !world.AreAsteroidsReadyAt(destination))
            return AbilityActivationResult.DestinationBlocked;

        var exclude = new Godot.Collections.Array<Rid> { ship.GetRid() };
        using var query = new PhysicsShapeQueryParameters2D
        {
            CollisionMask = CollisionLayers.Hitscan, Exclude = exclude, CollideWithBodies = true
        };
        var space = ship.GetWorld2D().DirectSpaceState;
        var transform = ship.GlobalTransform;
        transform.Origin = destination;
        var checkedShape = false;
        foreach (var id in ship.GetShapeOwners())
        {
            var owner = (uint)id;
            if (ship.IsShapeOwnerDisabled(owner)) continue;
            query.Transform = transform * ship.ShapeOwnerGetTransform(owner);
            var count = ship.ShapeOwnerGetShapeCount(owner);
            for (var i = 0; i < count; i++)
            {
                checkedShape = true;
                query.Shape = ship.ShapeOwnerGetShape(owner, i);
                using var results = (Godot.Collections.Array)space.IntersectShape(query, 1);
                if (results.Count != 0) return AbilityActivationResult.DestinationBlocked;
            }
        }
        return checkedShape ? AbilityActivationResult.Accepted : AbilityActivationResult.DestinationBlocked;
    }
}
