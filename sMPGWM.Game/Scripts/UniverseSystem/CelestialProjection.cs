using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public static class CelestialProjection
{
    public const float MaximumDisplacement = (1 - UniverseStreamingConfig.NearParallax) * UniverseStreamingConfig.ParallaxTransitionDistance;

    public static Vector2 RelativePosition(Vector2 bodyPosition, Vector2 cameraPosition)
    {
        var relative = bodyPosition - cameraPosition;
        var distance = relative.Length();
        var factor = 1 - MaximumDisplacement / (UniverseStreamingConfig.ParallaxTransitionDistance + distance);
        return relative * factor;
    }

    public static Vector2 RelativePosition(Vector2 bodyPosition, Vector2 anchorPosition, Vector2 cameraPosition)
        => bodyPosition - anchorPosition + RelativePosition(anchorPosition, cameraPosition);
}
