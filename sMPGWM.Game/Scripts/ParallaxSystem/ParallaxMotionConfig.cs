using System;

namespace sMPGWM.Scripts.ParallaxSystem;

public sealed class ParallaxMotionConfig
{
    public SpaceLayerOrder LayerOrder { get; init; } = SpaceLayerOrder.Default;
    public int LayerCount => LayerOrder.BackgroundLayerCount;
    public const int ColorChannels = 4;
    public const int CurrentGeneratorVersion = 1;
    public const long CoordinateTileLimit = 2_000_000_000L;
    internal const int UnwantedPriority = 0;
    internal const int VisiblePriority = 1;
    internal const int PrefetchPriority = 2;
    internal const int ByteMaximum = 255;
    internal const int MaximumResolution = 1024;
    internal const int MaximumTileWorldSize = 65536;
    internal const int MaximumWorkers = 8;
    internal const int MaximumGutter = 4;
    internal const int MaximumPrefetch = 4;
    internal const int MaximumSlots = 4096;
    internal const ulong HashX = 0x9E3779B97F4A7C15UL;
    internal const ulong HashY = 0xD1B54A32D192ED03UL;
    internal const ulong HashMultiplierA = 0xBF58476D1CE4E5B9UL;
    internal const ulong HashMultiplierB = 0x94D049BB133111EBUL;
    internal const int HashShiftA = 30;
    internal const int HashShiftB = 27;
    internal const int HashShiftC = 31;
    internal const int HashFractionShift = 11;
    internal const double HashFractionScale = 1.0 / 9007199254740992.0;
    internal const ulong FingerprintOffset = 14695981039346656037UL;
    internal const ulong FingerprintPrime = 1099511628211UL;
    internal const int FingerprintByteBits = 8;
    internal const ulong WarpSaltX = 0xA0761D6478BD642FUL;
    internal const ulong WarpSaltY = 0xE7037ED1A0B428DBUL;
    internal const ulong MaskSalt = 0x8EBC6AF09C88C6E3UL;
    internal const ulong ColorSalt = 0x589965CC75374CC3UL;
    internal const ulong StarXOffset = 0x1D8E4E27C47D124FUL;
    internal const ulong StarYOffset = 0xEB44ACCAB455D165UL;
    internal const ulong StarSizeOffset = 0xA4093822299F31D0UL;
    internal const ulong StarColorOffset = 0x082EFA98EC4E6C89UL;
    internal const double StarWarmGreen = 0.84;
    internal const double StarWarmBlue = 0.65;
    internal const double StarCoolRed = 0.68;
    internal const double StarCoolGreen = 0.82;
    internal const double StarCoolThreshold = 0.65;
    internal const double StarCoreFraction = 0.75;
    internal const double StarHaloFraction = 0.10;
    internal const double StarHaloScale = 3.0;
    internal const double CloudMaskWeight = 0.45;
    internal const double CloudDetailWeight = 0.55;
    internal const double CloudFilamentWeight = 0.20;
    internal const double CloudFilamentScale = 2.0;
    internal const double CloudPaletteScale = 0.41;
    internal const double NoiseOctaveFrequency = 2.0;
    internal const double NoiseOctaveAmplitude = 0.5;
    internal const int NoiseOctaves = 5;
    private static readonly double[] OctaveWeights = BuildOctaveWeights();
    internal static readonly double NoiseWeightReciprocal = ComputeNoiseWeightReciprocal();
    internal static double OctaveWeight(int octave) => OctaveWeights[octave];

    public int TileWorldSize { get; init; } = 2048;
    public int StarTileWorldSize { get; init; } = 512;
    public int CoarseResolution { get; init; } = 32;
    public int DetailResolution { get; init; } = 256;
    public int GutterPixels { get; init; } = 1;
    public int MaxResidentTiles { get; init; } = 384;
    public int MaxConcurrentBakes { get; init; } = 2;
    public int MaxUploadsPerFrame { get; init; } = 2;
    public long MaxUploadBytesPerFrame { get; init; } = 2L * 1024 * 1024;
    public int PrefetchTiles { get; init; } = 1;
    public long MaxCacheBytes { get; init; } = 128L * 1024 * 1024;
    public int CameraUpdatePriority { get; init; } = 1000;
    public long MaxCoordinateTile { get; init; } = CoordinateTileLimit;
    public ulong DevelopmentSeed { get; init; } = 0x534D5047574DUL;
    public int GeneratorVersion { get; init; } = CurrentGeneratorVersion;
    public int ParallaxDenominator { get; init; } = 100;
    public bool HazeEnabled { get; init; } = true;
    public double BaseRed { get; init; } = 0.006;
    public double BaseGreen { get; init; } = 0.009;
    public double BaseBlue { get; init; } = 0.021;

    internal SpaceLayer GetLayer(int layer) => LayerOrder.GetBackgroundLayer(layer);
    public bool IsLayerEnabled(int layer) => !GetLayer(layer).HideOnLowQuality || HazeEnabled;
    public int TileWorldSizeForLayer(int layer) => GetLayer(layer).UseStarTileSize ? StarTileWorldSize : TileWorldSize;

    public static ParallaxMotionConfig Low() => new() { DetailResolution = 128, HazeEnabled = false };
    public static ParallaxMotionConfig Medium() => new();
    public static ParallaxMotionConfig High() => new() { DetailResolution = 512, MaxCacheBytes = 448L * 1024 * 1024 };

    public int TextureSide(int resolution) => checked(resolution + GutterPixels * 2);
    public long TextureBytes(int resolution) => checked((long)TextureSide(resolution) * TextureSide(resolution) * ColorChannels);

    public void Validate()
    {
        ArgumentNullException.ThrowIfNull(LayerOrder);
        if (TileWorldSize <= 0 || TileWorldSize > MaximumTileWorldSize ||
            StarTileWorldSize <= 0 || StarTileWorldSize > MaximumTileWorldSize || CoarseResolution <= 0 || DetailResolution < CoarseResolution ||
            DetailResolution > MaximumResolution || GutterPixels < 1 || GutterPixels > MaximumGutter)
            throw new ArgumentOutOfRangeException(nameof(DetailResolution), "Invalid background tile dimensions.");
        if (MaxResidentTiles < Math.Max(1, LayerCount) || MaxResidentTiles > MaximumSlots ||
            MaxConcurrentBakes < 1 || MaxConcurrentBakes > MaximumWorkers || MaxUploadsPerFrame < 1 ||
            MaxUploadsPerFrame > MaxResidentTiles || PrefetchTiles < 0 || PrefetchTiles > MaximumPrefetch)
            throw new ArgumentOutOfRangeException(nameof(MaxResidentTiles), "Invalid background work limits.");
        var minimumBytes = checked(MaxResidentTiles * (TextureBytes(DetailResolution) + TextureBytes(CoarseResolution)) +
            TextureBytes(DetailResolution) * (MaxConcurrentBakes * 3L + MaxUploadsPerFrame * 2L));
        if (MaxCacheBytes < minimumBytes || MaxUploadBytesPerFrame < TextureBytes(DetailResolution))
            throw new ArgumentOutOfRangeException(nameof(MaxCacheBytes), "Background budgets cannot hold resident textures and transient bake/upload buffers.");
        if (MaxCoordinateTile <= 0 || MaxCoordinateTile > CoordinateTileLimit ||
            ParallaxDenominator <= 0 || GeneratorVersion != CurrentGeneratorVersion)
            throw new ArgumentOutOfRangeException(nameof(MaxCoordinateTile), "Unsupported background coordinates or generator version.");
        if (!IsUnit(BaseRed) || !IsUnit(BaseGreen) || !IsUnit(BaseBlue))
            throw new ArgumentOutOfRangeException(nameof(BaseRed), "Background colors must be finite values in [0, 1].");
        for (var i = 0; i < LayerCount; i++)
        {
            var layer = GetLayer(i);
            if (layer.ParallaxNumerator < 0 || !double.IsFinite(layer.NoiseScale) || layer.NoiseScale < 0 ||
                !double.IsFinite(layer.WarpScale) || layer.WarpScale < 0 ||
                !double.IsFinite(layer.WarpStrength) || layer.WarpStrength < 0 ||
                !IsUnit(layer.DensityThreshold) || !double.IsFinite(layer.DensitySoftness) || layer.DensitySoftness <= 0 ||
                !IsUnit(layer.Opacity) || !IsUnit(layer.ColdRed) || !IsUnit(layer.ColdGreen) || !IsUnit(layer.ColdBlue) ||
                !IsUnit(layer.WarmRed) || !IsUnit(layer.WarmGreen) || !IsUnit(layer.WarmBlue) ||
                !double.IsFinite(layer.StarCellSize) || layer.StarCellSize < 0 || !IsUnit(layer.StarProbability) ||
                !double.IsFinite(layer.StarMinRadius) || layer.StarMinRadius < 0 ||
                !double.IsFinite(layer.StarMaxRadius) || layer.StarMaxRadius < layer.StarMinRadius ||
                !IsUnit(layer.StarMinBrightness) || !IsUnit(layer.StarMaxBrightness) || layer.StarMaxBrightness < layer.StarMinBrightness)
                throw new ArgumentException($"Invalid background settings for '{layer.Name}'.", nameof(LayerOrder));
        }
    }

    public ulong AppearanceFingerprint
    {
        get
        {
            var hash = FingerprintOffset;
            Append(ref hash, (ulong)GeneratorVersion);
            Append(ref hash, (ulong)ParallaxDenominator);
            Append(ref hash, (ulong)TileWorldSize);
            Append(ref hash, (ulong)StarTileWorldSize);
            Append(ref hash, BaseRed); Append(ref hash, BaseGreen); Append(ref hash, BaseBlue);
            for (var i = 0; i < LayerCount; i++)
            {
                var layer = GetLayer(i);
                Append(ref hash, layer.UseStarTileSize ? 1UL : 0UL);
                Append(ref hash, layer.Salt); Append(ref hash, (ulong)layer.ParallaxNumerator);
                Append(ref hash, layer.NoiseScale); Append(ref hash, layer.WarpScale); Append(ref hash, layer.WarpStrength);
                Append(ref hash, layer.DensityThreshold); Append(ref hash, layer.DensitySoftness); Append(ref hash, layer.Opacity);
                Append(ref hash, layer.ColdRed); Append(ref hash, layer.ColdGreen); Append(ref hash, layer.ColdBlue);
                Append(ref hash, layer.WarmRed); Append(ref hash, layer.WarmGreen); Append(ref hash, layer.WarmBlue);
                Append(ref hash, layer.StarCellSize); Append(ref hash, layer.StarProbability);
                Append(ref hash, layer.StarMinRadius); Append(ref hash, layer.StarMaxRadius);
                Append(ref hash, layer.StarMinBrightness); Append(ref hash, layer.StarMaxBrightness);
                Append(ref hash, layer.Opaque ? 1UL : 0UL);
            }
            return hash;
        }
    }

    private static bool IsUnit(double value) => double.IsFinite(value) && value >= 0 && value <= 1;
    private static double[] BuildOctaveWeights()
    {
        var weights = new double[NoiseOctaves];
        var weight = 1.0;
        for (var octave = 0; octave < weights.Length; octave++)
        {
            weights[octave] = weight;
            weight *= NoiseOctaveAmplitude;
        }
        return weights;
    }

    private static double ComputeNoiseWeightReciprocal()
    {
        var total = 0.0;
        foreach (var weight in OctaveWeights) total += weight;
        return 1 / total;
    }

    private static void Append(ref ulong hash, double value) => Append(ref hash, BitConverter.DoubleToUInt64Bits(value));
    private static void Append(ref ulong hash, ulong value)
    {
        for (var i = 0; i < sizeof(ulong); i++)
        {
            hash = unchecked((hash ^ (byte)value) * FingerprintPrime);
            value >>= FingerprintByteBits;
        }
    }
}
