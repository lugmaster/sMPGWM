using System;
using Godot;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

internal readonly struct UniverseMapProjection
{
    public float Scale { get; }
    private readonly Vector2 _origin;
    private readonly Vector2 _offset;

    public UniverseMapProjection(Rect2 worldBounds, Vector2 viewSize, float padding)
    {
        if (!worldBounds.Position.IsFinite() || !worldBounds.Size.IsFinite() ||
            worldBounds.Size.X <= 0 || worldBounds.Size.Y <= 0 ||
            !viewSize.IsFinite() || !float.IsFinite(padding) || padding < 0 ||
            viewSize.X <= padding * 2 || viewSize.Y <= padding * 2)
            throw new ArgumentOutOfRangeException(nameof(worldBounds), "Map bounds and available drawing area must be finite and positive.");
        var available = viewSize - Vector2.One * (padding * 2);
        Scale = Math.Min(available.X / worldBounds.Size.X, available.Y / worldBounds.Size.Y);
        _origin = worldBounds.Position;
        _offset = (viewSize - worldBounds.Size * Scale) * .5f;
    }

    public Vector2 Project(Vector2 position) => _offset + (position - _origin) * Scale;
}
