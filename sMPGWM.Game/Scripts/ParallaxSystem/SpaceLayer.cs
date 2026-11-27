namespace sMPGWM.Scripts.ParallaxSystem;

public sealed class SpaceLayer
{
    public string Name { get; init; } = "";
    public bool IsCelestial { get; init; }
    public bool UseStarTileSize { get; init; }
    public bool HideOnLowQuality { get; init; }
    // Background layers only; celestial projection uses GameConfig.CelestialParallaxFactor.
    public int ParallaxNumerator { get; init; }
    public ulong Salt { get; init; }
    public double NoiseScale { get; init; }
    public double WarpScale { get; init; }
    public double WarpStrength { get; init; }
    public double DensityThreshold { get; init; }
    public double DensitySoftness { get; init; } = 0.3;
    public double Opacity { get; init; }
    public double ColdRed { get; init; }
    public double ColdGreen { get; init; }
    public double ColdBlue { get; init; }
    public double WarmRed { get; init; }
    public double WarmGreen { get; init; }
    public double WarmBlue { get; init; }
    public double StarCellSize { get; init; }
    public double StarProbability { get; init; }
    public double StarMinRadius { get; init; }
    public double StarMaxRadius { get; init; }
    public double StarMinBrightness { get; init; }
    public double StarMaxBrightness { get; init; }
    public bool Opaque { get; init; }
}
