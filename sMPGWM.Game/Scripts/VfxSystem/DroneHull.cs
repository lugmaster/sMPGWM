using Godot;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class DroneHull
{
    private const int Sectors = 64;
    private readonly Vector2[] _points = new Vector2[Sectors];
    internal float SwarmRadius { get; }

    internal DroneHull(Image hull, float radius)
    {
        SwarmRadius = radius + Mathf.Clamp(radius * .42f, 20, 42);
        var size = hull.GetSize();
        var center = (Vector2)size * .5f;
        if (hull.GetFormat() != Image.Format.Rgba8) hull.Convert(Image.Format.Rgba8);
        var pixels = hull.GetData();
        var limit = Mathf.CeilToInt(center.Length());
        var fallback = Vector2.Zero;
        for (var i = 0; i < size.X * size.Y; i++)
        {
            if (pixels[4 * i + 3] < 128) continue;
            fallback = new Vector2(i % size.X + .5f, i / size.X + .5f) - center;
            break;
        }
        // Sample back from the outline, skipping holes between the wings and fuselage.
        for (var i = 0; i < Sectors; i++)
        {
            var direction = Vector2.FromAngle(i * (Mathf.Tau / Sectors));
            var depth = -1;
            for (var distance = limit; distance >= 0; distance--)
            {
                var p = (Vector2I)(center + direction * distance).Floor();
                if ((uint)p.X >= size.X || (uint)p.Y >= size.Y || pixels[4 * (p.Y * size.X + p.X) + 3] < 128) continue;
                fallback = (Vector2)p + Vector2.One * .5f - center;
                if (depth < 0) depth = Mathf.RoundToInt(distance * (.55f + .06f * (i % 5)));
                if (distance <= depth) break;
            }
            _points[i] = fallback;
        }
    }

    internal Vector2 Impact(float localAngle) =>
        _points[Mathf.RoundToInt(localAngle * (Sectors / Mathf.Tau)) & (Sectors - 1)];
}
