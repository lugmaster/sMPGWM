using Godot;

namespace sMPGWM.Scripts.ShipSystem;

internal sealed class PreparedShipAssets
{
    internal Texture2D Texture { get; }
    internal Texture2D ShieldMask { get; }
    internal Vector2[] Collider { get; }
    internal Rect2 ColliderBounds { get; }
    internal float ColliderRadiusSquared { get; }

    internal PreparedShipAssets(Texture2D texture, Vector2[] collider, Texture2D shieldMask)
    {
        Texture = texture;
        ShieldMask = shieldMask;
        Collider = collider;
        var bounds = new Rect2(collider[0], Vector2.Zero);
        foreach (var point in collider)
        {
            bounds = bounds.Expand(point);
            ColliderRadiusSquared = Mathf.Max(ColliderRadiusSquared, point.LengthSquared());
        }
        ColliderBounds = bounds;
    }
}
