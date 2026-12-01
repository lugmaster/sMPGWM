using System;
using Godot;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

internal static class RadarFieldGeometry
{
    internal const int Segments = 64;
    internal const int Capacity = Segments * 2;

    internal static int IntersectDiscs(Vector2 radarCenter, double radarRadius, Vector2 fieldCenter,
        double fieldRadius, Span<Vector2> points)
    {
        var dx = (double)fieldCenter.X - radarCenter.X;
        var dy = (double)fieldCenter.Y - radarCenter.Y;
        var distance = Math.Sqrt(dx * dx + dy * dy);
        if (radarRadius <= 0 || fieldRadius <= 0 || distance >= radarRadius + fieldRadius) return 0;
        if (distance + fieldRadius <= radarRadius) return Circle(fieldCenter, fieldRadius, points);
        if (distance + radarRadius <= fieldRadius) return Circle(radarCenter, radarRadius, points);

        var angle = Math.Atan2(dy, dx);
        var radarArc = Math.Acos(Math.Clamp((distance * distance + radarRadius * radarRadius - fieldRadius * fieldRadius) /
            (2 * distance * radarRadius), -1, 1));
        var fieldArc = Math.Acos(Math.Clamp((distance * distance + fieldRadius * fieldRadius - radarRadius * radarRadius) /
            (2 * distance * fieldRadius), -1, 1));
        var radarSteps = Math.Max(2, (int)Math.Ceiling(radarArc / Math.PI * Segments));
        var fieldSteps = Math.Max(2, (int)Math.Ceiling(fieldArc / Math.PI * Segments));
        var count = 0;
        for (var i = 0; i <= radarSteps; i++)
            points[count++] = Point(radarCenter, radarRadius, angle - radarArc + 2 * radarArc * i / radarSteps);
        // The intersection endpoints already belong to the first arc.
        for (var i = 1; i < fieldSteps; i++)
            points[count++] = Point(fieldCenter, fieldRadius, angle + Math.PI - fieldArc + 2 * fieldArc * i / fieldSteps);
        return count;
    }

    private static int Circle(Vector2 center, double radius, Span<Vector2> points)
    {
        for (var i = 0; i < Segments; i++) points[i] = Point(center, radius, Math.Tau * i / Segments);
        return Segments;
    }

    private static Vector2 Point(Vector2 center, double radius, double angle) =>
        new((float)(center.X + radius * Math.Cos(angle)), (float)(center.Y + radius * Math.Sin(angle)));
}
