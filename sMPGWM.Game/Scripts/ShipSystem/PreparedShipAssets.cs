using Godot;

namespace sMPGWM.Scripts.ShipSystem;

internal sealed class PreparedShipAssets(Texture2D texture, Vector2[] collider)
{
    internal Texture2D Texture { get; } = texture;
    internal Vector2[] Collider { get; } = collider;
}
