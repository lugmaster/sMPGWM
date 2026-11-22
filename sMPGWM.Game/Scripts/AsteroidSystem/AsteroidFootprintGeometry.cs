using System;
using Godot;
using Point = sMPGWM.Scripts.AsteroidSystem.AsteroidFootprintPoint;

namespace sMPGWM.Scripts.AsteroidSystem;

internal static class AsteroidFootprintGeometry
{
    internal static Vector2[] RotatedCells(AsteroidAppearanceDefinition appearance, float rotation)
    {
        var result = new Vector2[appearance.FootprintCells.Count * 4];
        var cosine = Math.Cos(rotation);
        var sine = Math.Sin(rotation);
        var half = new Vector2(appearance.CanonicalSize.X * 0.5f, appearance.CanonicalSize.Y * 0.5f);
        for (var c = 0; c < appearance.FootprintCells.Count; c++)
        {
            var cell = appearance.FootprintCells[c];
            Put(c * 4, cell.X * 64 - half.X, cell.Y * 64 - half.Y);
            Put(c * 4 + 1, (cell.X + 1) * 64 - half.X, cell.Y * 64 - half.Y);
            Put(c * 4 + 2, (cell.X + 1) * 64 - half.X, (cell.Y + 1) * 64 - half.Y);
            Put(c * 4 + 3, cell.X * 64 - half.X, (cell.Y + 1) * 64 - half.Y);
        }
        return result;
        void Put(int index, float x, float y) => result[index] = new Vector2((float)(x * cosine - y * sine), (float)(x * sine + y * cosine));
    }

    internal static bool InsideDisc(Vector2[] offsets, Vector2 position, Vector2 center, double radius)
    {
        var x = (double)position.X - center.X;
        var y = (double)position.Y - center.Y;
        foreach (var offset in offsets)
            if ((x + offset.X) * (x + offset.X) + (y + offset.Y) * (y + offset.Y) > radius * radius) return false;
        return true;
    }

    internal static double IntersectionArea(Vector2[] left, Vector2 leftPosition, Vector2[] right, Vector2 rightPosition)
    {
        var area = 0.0;
        var deltaX = (double)rightPosition.X - leftPosition.X;
        var deltaY = (double)rightPosition.Y - leftPosition.Y;
        Span<Point> first = stackalloc Point[12];
        Span<Point> second = stackalloc Point[12];
        for (var a = 0; a < left.Length; a += 4)
            for (var b = 0; b < right.Length; b += 4)
            {
                for (var i = 0; i < 4; i++) first[i] = new Point(left[a + i].X, left[a + i].Y);
                var count = 4;
                for (var edge = 0; edge < 4 && count > 0; edge++)
                {
                    var start = right[b + edge];
                    var end = right[b + (edge + 1) % 4];
                    var origin = new Point(start.X + deltaX, start.Y + deltaY);
                    var direction = new Point((double)end.X - start.X, (double)end.Y - start.Y);
                    var output = 0;
                    var previous = first[count - 1];
                    var previousDistance = Cross(direction, previous - origin);
                    for (var i = 0; i < count; i++)
                    {
                        var current = first[i];
                        var distance = Cross(direction, current - origin);
                        if ((distance >= 0) != (previousDistance >= 0))
                        {
                            var ratio = previousDistance / (previousDistance - distance);
                            second[output++] = previous + (current - previous) * ratio;
                        }
                        if (distance >= 0) second[output++] = current;
                        previous = current;
                        previousDistance = distance;
                    }
                    second[..output].CopyTo(first);
                    count = output;
                }
                var twiceArea = 0.0;
                for (var i = 0; i < count; i++) twiceArea += Cross(first[i], first[(i + 1) % count]);
                area += Math.Abs(twiceArea) * 0.5;
            }
        return area;
    }

    private static double Cross(Point left, Point right) => left.X * right.Y - left.Y * right.X;

}
