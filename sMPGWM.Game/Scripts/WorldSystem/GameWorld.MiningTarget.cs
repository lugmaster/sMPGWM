using System;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.CollisionSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private bool TryGetMiningSurface(long id, long generation, Vector2 origin, float range,
        out PreparedAsteroidAppearance appearance, out Transform2D transform)
    {
        appearance = null!;
        transform = default;
        if (!origin.IsFinite() || !float.IsFinite(range) || range <= 0 ||
            !_asteroidInstances.TryGetValue(id, out var owner) || owner.Field.Generation != generation ||
            !IsSelectableAsteroid(owner.Record, generation, owner.Mining)) return false;
        var record = owner.Record;
        appearance = _asteroidAssets!.Appearances[record.AppearanceIndex];
        transform = new(record.Rotation, record.Position);
        var reach = range + appearance.Radius;
        return origin.DistanceSquaredTo(record.Position) <= reach * reach;
    }

    internal bool IsMiningTargetInRange(long id, long generation, Vector2 origin, float range)
    {
        if (!TryGetMiningSurface(id, generation, origin, range, out var appearance, out var transform)) return false;
        if (origin.DistanceTo(transform.Origin) + appearance.Radius <= range) return true;
        foreach (var polygon in appearance.Polygons)
            if (PolygonCollision.OverlapsCircle(polygon, transform, origin, range)) return true;
        return false;
    }

    internal bool TryGetMiningStroke(long id, long generation, Vector2 origin, float range, ulong seed,
        out Vector2 start, out Vector2 end)
    {
        start = end = default;
        if (!TryGetMiningSurface(id, generation, origin, range, out var appearance, out var transform)) return false;
        var localOrigin = transform.BasisXformInv(origin - transform.Origin);
        var inReach = localOrigin.Length() + appearance.Radius <= range;
        var rangeSquared = range * range;
        var totalArea = 0f;
        Vector2 anchor = default, edgeA = default, edgeB = default;
        foreach (var polygon in appearance.Polygons)
        {
            var nearest = inReach ? polygon[0] : ClosestMiningPoint(polygon, localOrigin);
            if (nearest.DistanceSquaredTo(localOrigin) > rangeSquared) continue;

            // Sample a triangle by area. Its anchor is reachable even for a sliver of a rotated rock.
            var previous = polygon[^1];
            foreach (var current in polygon)
            {
                var area = MathF.Abs((previous - nearest).Cross(current - nearest));
                totalArea += area;
                if (area > 0 && Unit() * totalArea < area)
                {
                    anchor = nearest;
                    edgeA = previous;
                    edgeB = current;
                }
                previous = current;
            }
        }
        if (totalArea <= 0) return false;
        start = Sample();
        end = start.MoveToward(Sample(), 6 + 8 * Unit());
        return start.DistanceSquaredTo(origin) <= rangeSquared && end.DistanceSquaredTo(origin) <= rangeSquared;

        float Unit() => (AsteroidSeed.Mix(unchecked(seed += 0x9E3779B97F4A7C15UL)) >> 40) * (1f / 16777216);

        Vector2 Sample()
        {
            var far = edgeA.Lerp(edgeB, 0.02f + 0.96f * Unit());
            if (far.DistanceSquaredTo(localOrigin) > rangeSquared)
            {
                // Clip the ray from this triangle's anchor to the range circle before sampling along it.
                var direction = (far - anchor).Normalized();
                var offset = localOrigin - anchor;
                var projection = offset.Dot(direction);
                var distance = projection + MathF.Sqrt(projection * projection + (rangeSquared - offset.LengthSquared()));
                far = anchor + direction * distance;
            }
            return transform * anchor.Lerp(far, 0.98f * MathF.Sqrt(Unit()));
        }
    }

    private static Vector2 ClosestMiningPoint(Vector2[] polygon, Vector2 origin)
    {
        if (Geometry2D.IsPointInPolygon(origin, polygon)) return origin;
        var nearest = polygon[^1];
        var previous = nearest;
        foreach (var current in polygon)
        {
            var point = Geometry2D.GetClosestPointToSegment(origin, previous, current);
            if (origin.DistanceSquaredTo(point) < origin.DistanceSquaredTo(nearest)) nearest = point;
            previous = current;
        }
        return nearest;
    }
}
