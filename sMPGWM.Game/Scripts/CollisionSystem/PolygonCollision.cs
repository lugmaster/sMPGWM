using Godot;

namespace sMPGWM.Scripts.CollisionSystem;

internal static class PolygonCollision
{
    internal static bool OverlapsCircle(Vector2[] polygon, Transform2D transform, Vector2 center, float radius)
    {
        transform.Origin -= center;
        var radiusSquared = radius * radius;
        var previous = transform * polygon[^1];
        foreach (var point in polygon)
        {
            var current = transform * point;
            if (Geometry2D.GetClosestPointToSegment(Vector2.Zero, previous, current).LengthSquared() <= radiusSquared)
                return true;
            previous = current;
        }
        return Geometry2D.IsPointInPolygon(transform.AffineInverse().Origin, polygon);
    }
}
