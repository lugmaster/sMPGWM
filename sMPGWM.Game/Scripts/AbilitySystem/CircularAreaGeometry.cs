using System;
using Godot;

namespace sMPGWM.Scripts.AbilitySystem;

public static class CircularAreaGeometry
{
    public static bool Overlaps(Vector2 center, float radius, ReadOnlySpan<Vector2> hull)
    {
        if (hull.Length < 3) return false;
        var inside = false;
        var squaredRadius = (double)radius * radius;
        var previous = hull[^1] - center;
        foreach (var vertex in hull)
        {
            var current = vertex - center;
            var edge = current - previous;
            var length = (double)edge.X * edge.X + (double)edge.Y * edge.Y;
            var t = length == 0 ? 0 : Math.Clamp(-((double)previous.X * edge.X + (double)previous.Y * edge.Y) / length, 0, 1);
            var x = previous.X + t * edge.X;
            var y = previous.Y + t * edge.Y;
            if (x * x + y * y <= squaredRadius) return true;
            if ((previous.Y > 0) != (current.Y > 0) &&
                previous.X + (double)(current.X - previous.X) * -previous.Y / (current.Y - previous.Y) > 0)
                inside = !inside;
            previous = current;
        }
        return inside;
    }

    public static double LinearIntensity(Vector2 center, float radius, Vector2 shipCenter, ReadOnlySpan<Vector2> hull)
    {
        var offset = shipCenter - center;
        var distance = Math.Sqrt((double)offset.X * offset.X + (double)offset.Y * offset.Y);
        if (distance == 0) return 1;
        var ux = offset.X / distance;
        var uy = offset.Y / distance;
        var contact = 0d;
        var previous = shipCenter - hull[^1];
        foreach (var vertex in hull)
        {
            var current = shipCenter - vertex;
            var ax = previous.X * ux + previous.Y * uy;
            var ay = -previous.X * uy + previous.Y * ux;
            var bx = current.X * ux + current.Y * uy;
            var by = -current.X * uy + current.Y * ux;
            // Ray exit from the circle-expanded hull: endpoint circles and edge strips.
            var discriminant = (double)radius * radius - ay * ay;
            if (discriminant >= 0) contact = Math.Max(contact, ax + Math.Sqrt(discriminant));
            var ex = bx - ax;
            var ey = by - ay;
            var length = Math.Sqrt(ex * ex + ey * ey);
            if (length > 0 && Math.Abs(ey) > 1e-12)
            {
                var nx = -ey / length;
                var ny = ex / length;
                for (var sign = -1; sign <= 1; sign += 2)
                {
                    var t = -(ay + sign * radius * ny) / ey;
                    if (t >= 0 && t <= 1)
                        contact = Math.Max(contact, ax + t * ex + sign * radius * nx);
                }
            }
            previous = current;
        }
        return contact <= 0 ? 0 : Math.Clamp(1 - distance / contact, 0, 1);
    }
}
