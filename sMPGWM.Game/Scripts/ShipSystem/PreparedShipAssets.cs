using Godot;

namespace sMPGWM.Scripts.ShipSystem;

internal sealed class PreparedShipAssets(Texture2D texture, Vector2[] collider)
{
    internal Texture2D Texture { get; } = texture;
    internal Vector2[] Collider { get; } = collider;
    internal Rect2 ColliderBounds { get; } = Bounds(collider);

    private static Rect2 Bounds(Vector2[] points)
    {
        var bounds = new Rect2(points[0], Vector2.Zero);
        for (var i = 1; i < points.Length; i++) bounds = bounds.Expand(points[i]);
        return bounds;
    }
}
