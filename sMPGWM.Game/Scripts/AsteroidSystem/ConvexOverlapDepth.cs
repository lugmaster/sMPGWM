using System;
using Godot;

namespace sMPGWM.Scripts.AsteroidSystem;

internal static class ConvexOverlapDepth
{
    // Minimum separating translation for convex polygons; disjoint or touching polygons return zero.
    internal static double Measure(ReadOnlySpan<Vector2> first, ReadOnlySpan<Vector2> second)
    {
        Validate(first);
        Validate(second);
        var minimum = double.PositiveInfinity;
        if (!MeasureAxes(first, first, second, ref minimum) || !MeasureAxes(second, first, second, ref minimum)) return 0;
        if (!double.IsFinite(minimum)) throw new ArgumentException("Convex polygons must have nonzero edges.");
        return minimum;
    }

    private static bool MeasureAxes(ReadOnlySpan<Vector2> edges, ReadOnlySpan<Vector2> first,
        ReadOnlySpan<Vector2> second, ref double minimum)
    {
        for (var i = 0; i < edges.Length; i++)
        {
            var start = edges[i];
            var end = edges[(i + 1) % edges.Length];
            var dx = (double)end.X - start.X;
            var dy = (double)end.Y - start.Y;
            var length = Math.Sqrt(dx * dx + dy * dy);
            if (length == 0) continue;
            var x = -dy / length;
            var y = dx / length;
            Project(first, x, y, out var firstMin, out var firstMax);
            Project(second, x, y, out var secondMin, out var secondMax);
            if (firstMax <= secondMin || secondMax <= firstMin) return false;
            minimum = Math.Min(minimum, Math.Min(firstMax - secondMin, secondMax - firstMin));
        }
        return true;
    }

    private static void Project(ReadOnlySpan<Vector2> vertices, double x, double y, out double min, out double max)
    {
        min = double.PositiveInfinity;
        max = double.NegativeInfinity;
        foreach (var vertex in vertices)
        {
            var projected = vertex.X * x + vertex.Y * y;
            min = Math.Min(min, projected);
            max = Math.Max(max, projected);
        }
    }

    private static void Validate(ReadOnlySpan<Vector2> vertices)
    {
        if (vertices.Length < 3) throw new ArgumentException("Convex polygons require at least three vertices.");
        foreach (var vertex in vertices)
            if (!vertex.IsFinite()) throw new ArgumentException("Convex polygon vertices must be finite.");
    }
}
