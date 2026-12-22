using System;
using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.CollisionSystem;

public sealed class HitscanQuery : IDisposable
{
    // Shields currently protect the hull surface; no independent shield geometry is authored.
    private readonly PhysicsRayQueryParameters2D _query = new()
    {
        CollisionMask = CollisionLayers.Hitscan,
        CollideWithBodies = true, CollideWithAreas = false, HitFromInside = true
    };
    private readonly Godot.Collections.Array<Rid> _excluded = new();
    private bool _includeStations = true;
    private readonly RayCast2D _ray = new()
    {
        Enabled = false, Visible = false, TopLevel = true, ExcludeParent = false,
        CollisionMask = CollisionLayers.Hitscan,
        CollideWithBodies = true, CollideWithAreas = false, HitFromInside = true
    };

    public void Prepare(GameWorld world, ShipController shooter, TargetCategories targets, long selectedStationId = 0) =>
        Prepare(world, shooter.EntityId, shooter.ShipRuntime.FactionId, targets, selectedStationId);

    internal void Prepare(GameWorld world, string shooterId, int factionId, TargetCategories targets, long selectedStationId = 0)
    {
        Reset(world, selectedStationId > 0);
        foreach (var other in world.Ships)
        {
            var self = other.EntityId == shooterId;
            if ((self || other.ShipRuntime.IsAlive) && !targets.Allows(factionId, other.ShipRuntime.FactionId, self))
                Exclude(other.GetRid());
        }
        if (selectedStationId <= 0 || world.StationPool is not { } pool) return;
        for (var i = 0; i < pool.ActiveCount; i++)
        {
            var body = pool.ActiveBody(i);
            if (body.StationInstanceId != selectedStationId || !targets.Allows(factionId, body.FactionId, false))
                Exclude(body.GetRid());
        }
    }

    public void PrepareTool(GameWorld world, ShipController shooter)
    {
        Reset(world, true);
        Exclude(shooter.GetRid());
    }

    private void Reset(GameWorld world, bool includeStations)
    {
        if (_ray.GetParent() == null) world.AddChild(_ray);
        if (_includeStations != includeStations)
        {
            _includeStations = includeStations;
            _query.CollisionMask = _ray.CollisionMask = includeStations
                ? CollisionLayers.Hitscan : CollisionLayers.Hitscan & ~CollisionLayers.Structure;
        }
        _ray.ClearExceptions();
        _excluded.Clear();
    }

    private void Exclude(Rid body)
    {
        _excluded.Add(body);
        _ray.AddExceptionRid(body);
    }

    public HitscanContact Cast(Vector2 origin, Vector2 endpoint)
    {
        if (!origin.IsFinite() || !endpoint.IsFinite()) throw new ArgumentException("Invalid hitscan segment.");
        // RayCast2D substitutes a short vertical ray for a zero-length segment.
        if (origin == endpoint) return CastPoint(origin);
        _ray.GlobalTransform = new Transform2D(0, origin);
        _ray.TargetPosition = endpoint - origin;
        _ray.ForceRaycastUpdate();
        if (!_ray.IsColliding()) return new(false, endpoint, Vector2.Zero, null);
        var normal = _ray.GetCollisionNormal();
        if (normal.IsZeroApprox()) normal = (origin - endpoint).Normalized();
        var collider = _ray.GetCollider();
        return new(true, _ray.GetCollisionPoint(), normal, collider as ShipController)
        { AsteroidInstanceId = (collider as AsteroidSystem.AsteroidBody)?.AsteroidInstanceId ?? 0,
            StationInstanceId = (collider as SpaceStationSystem.SpaceStationBody)?.StationInstanceId ?? 0 };
    }

    private HitscanContact CastPoint(Vector2 origin)
    {
        _query.From = _query.To = origin;
        _query.Exclude = _excluded;
        using var hit = _ray.GetWorld2D().DirectSpaceState.IntersectRay(_query);
        if (hit.Count == 0) return new(false, origin, Vector2.Zero, null);
        var collider = hit["collider"].AsGodotObject();
        return new(true, hit["position"].AsVector2(), hit["normal"].AsVector2(), collider as ShipController)
        { AsteroidInstanceId = (collider as AsteroidSystem.AsteroidBody)?.AsteroidInstanceId ?? 0,
            StationInstanceId = (collider as SpaceStationSystem.SpaceStationBody)?.StationInstanceId ?? 0 };
    }

    public void Dispose()
    {
        _query.Dispose();
        _excluded.Clear();
        if (GodotObject.IsInstanceValid(_ray)) _ray.Free();
    }
}
