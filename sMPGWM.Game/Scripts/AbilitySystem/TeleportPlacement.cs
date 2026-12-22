using Godot;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.AbilitySystem;

internal partial class TeleportPlacement : ShapeCast2D
{
    private readonly int[] _owners;
    private Transform2D _lastPose;
    private long _nextCheck;
    private bool _clear;

    internal TeleportPlacement(ShipController ship)
    {
        Enabled = false;
        Visible = false;
        TargetPosition = Vector2.Zero;
        CollisionMask = CollisionLayers.Hitscan;
        MaxResults = 1;
        AddExceptionRid(ship.GetRid());
        _owners = ship.GetShapeOwners();
    }

    internal bool Preview(GameWorld world, ShipController ship, Vector2 destination, long tick)
    {
        var pose = ship.GlobalTransform;
        pose.Origin = destination;
        if (pose != _lastPose || tick >= _nextCheck)
        {
            _lastPose = pose;
            _nextCheck = tick + SimulationTiming.StepsPerNetworkTick;
            _clear = world.AreAsteroidsReadyAt(destination) && Fits(ship, destination, this);
        }
        return _clear;
    }

    internal static AbilityActivationResult Validate(GameWorld world, ShipController ship, Vector2 destination, double range)
    {
        if (!destination.IsFinite() || ship.GlobalPosition.DistanceSquaredTo(destination) > range * range)
            return AbilityActivationResult.OutOfRange;
        if (destination == ship.GlobalPosition || !ship.IsInsideTree() || !world.AreAsteroidsReadyAt(destination))
            return AbilityActivationResult.DestinationBlocked;

        return Fits(ship, destination, null) ? AbilityActivationResult.Accepted : AbilityActivationResult.DestinationBlocked;
    }

    private static bool Fits(ShipController ship, Vector2 destination, TeleportPlacement? preview)
    {
        using var query = preview == null ? new PhysicsShapeQueryParameters2D
        {
            CollisionMask = CollisionLayers.Hitscan, Exclude = [ship.GetRid()], CollideWithBodies = true
        } : null;
        var transform = ship.GlobalTransform;
        transform.Origin = destination;
        var checkedShape = false;
        foreach (var id in preview?._owners ?? ship.GetShapeOwners())
        {
            var owner = (uint)id;
            if (ship.IsShapeOwnerDisabled(owner)) continue;
            var pose = transform * ship.ShapeOwnerGetTransform(owner);
            var count = ship.ShapeOwnerGetShapeCount(owner);
            for (var i = 0; i < count; i++)
            {
                checkedShape = true;
                var shape = ship.ShapeOwnerGetShape(owner, i);
                if (preview != null)
                {
                    preview.GlobalTransform = pose;
                    preview.Shape = shape;
                    preview.ForceShapecastUpdate();
                    if (preview.IsColliding()) return false;
                    continue;
                }
                query!.Transform = pose;
                query.Shape = shape;
                using var results = (Godot.Collections.Array)ship.GetWorld2D().DirectSpaceState.IntersectShape(query, 1);
                if (results.Count != 0) return false;
            }
        }
        return checkedShape;
    }
}
