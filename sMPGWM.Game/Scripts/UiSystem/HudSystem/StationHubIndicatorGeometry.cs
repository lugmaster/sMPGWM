using System;
using Godot;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

internal static class StationHubIndicatorGeometry
{
    internal static bool WriteTriangle(Vector2 point, Rect2 viewport, Span<Vector2> triangle)
    {
        if (triangle.Length < 3) throw new ArgumentException("Triangle requires three points.", nameof(triangle));
        if (!point.IsFinite() || !viewport.HasPoint(point)) return false;
        triangle[0] = point + new Vector2(-5, -8);
        triangle[1] = point + new Vector2(5, -8);
        triangle[2] = point;
        return true;
    }
}
