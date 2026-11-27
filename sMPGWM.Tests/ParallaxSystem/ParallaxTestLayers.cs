using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Tests.ParallaxSystem;

internal static class ParallaxTestLayers
{
    internal static readonly SpaceLayer Celestials = new() { Name = "Celestials", IsCelestial = true, ParallaxNumerator = 3 };
    internal static readonly SpaceLayerOrder Order = new(
        Cloud("DeepSpace", 1, 11, opaque: true),
        Cloud("DistantCloud", 2, 22),
        Cloud("MainCloud", 3, 33),
        Stars("FarStars", 3, 44),
        Cloud("Haze", 115, 55, hideOnLow: true),
        Celestials,
        Stars("NearStars", 90, 66));

    internal static ParallaxMotionConfig Config() => new() { LayerOrder = Order };

    internal static SpaceLayer Cloud(string name, int numerator, ulong salt, bool opaque = false, bool hideOnLow = false)
        => new()
        {
            Name = name, ParallaxNumerator = numerator, Salt = salt,
            NoiseScale = 0.0015, WarpScale = 0.0007, WarpStrength = 450,
            DensityThreshold = 0.38, Opacity = 0.7,
            ColdRed = 0.13, ColdGreen = 0.37, ColdBlue = 0.56,
            WarmRed = 0.65, WarmGreen = 0.20, WarmBlue = 0.29,
            Opaque = opaque, HideOnLowQuality = hideOnLow
        };

    internal static SpaceLayer Stars(string name, int numerator, ulong salt)
        => new()
        {
            Name = name, ParallaxNumerator = numerator, Salt = salt, UseStarTileSize = true,
            StarCellSize = 112, StarProbability = 0.3, StarMinRadius = 0.8, StarMaxRadius = 1.8,
            StarMinBrightness = 0.35, StarMaxBrightness = 0.65
        };
}
