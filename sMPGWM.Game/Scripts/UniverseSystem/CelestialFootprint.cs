using System;
using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public static class CelestialFootprint
{
    public static float Radius(UniverseBody body, float factor)
    {
        if (!float.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        return body.Radius / factor;
    }

    public static Rect2 Bounds(UniverseBody body, float factor)
    {
        var extent = Vector2.One * Radius(body, factor);
        return new Rect2(body.Position - extent, extent * 2);
    }

    public static bool Intersects(UniverseBody body, float factor, Rect2 bounds, float margin = 0)
    {
        var radius = Radius(body, factor) + margin;
        var nearest = body.Position.Clamp(bounds.Position, bounds.End);
        var distanceSquared = body.Position.DistanceSquaredTo(nearest);
        var radiusSquared = radius * radius;
        return distanceSquared <= radiusSquared || Mathf.IsEqualApprox(distanceSquared, radiusSquared);
    }
}
