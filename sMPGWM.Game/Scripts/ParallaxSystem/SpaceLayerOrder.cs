using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Scripts.ParallaxSystem;

public sealed class SpaceLayerOrder
{
    // Back to front. Comment out whole entries to disable them, or copy an entry to add a layer.
    // Give new backgrounds unique names and salts. Opaque backgrounds must be first if included.
    // Celestials renders suns, planets, and moons; an empty list leaves only the solid backdrop.
    private static readonly SpaceLayer[] DefaultLayers =
    [
        new()
        {
            Name = "DeepSpace",
            ParallaxNumerator = 1,
            Salt = 0x243F6A8885A308D3UL,
            NoiseScale = 0.00012, 
            WarpScale = 0.00008, 
            WarpStrength = 1400,
            DensityThreshold = 0.22, 
            Opacity = 0.045,
            ColdRed = 0.12, 
            ColdGreen = 0.19, 
            ColdBlue = 0.36,
            WarmRed = 0.25, 
            WarmGreen = 0.12, 
            WarmBlue = 0.33,
            StarCellSize = 128, 
            StarProbability = 0.30, 
            StarMinRadius = 0.8, 
            StarMaxRadius = 1.8,
            StarMinBrightness = 0.22, 
            StarMaxBrightness = 0.50, 
            Opaque = true
        },
        new()
        {
            Name = "DistantNebula", ParallaxNumerator = 2, Salt = 0x13198A2E03707344UL,
            NoiseScale = 0.0004, WarpScale = 0.0002, WarpStrength = 1400,
            DensityThreshold = 0.33, Opacity = 0.32,
            ColdRed = 0.12, ColdGreen = 0.23, ColdBlue = 0.48,
            WarmRed = 0.35, WarmGreen = 0.12, WarmBlue = 0.36
        },
        new()
        {
            Name = "MainNebula", ParallaxNumerator = 3, Salt = 0xA4093822299F31D0UL,
            NoiseScale = 0.0015, WarpScale = 0.0007, WarpStrength = 450,
            DensityThreshold = 0.38, Opacity = 0.70,
            ColdRed = 0.13, ColdGreen = 0.37, ColdBlue = 0.56,
            WarmRed = 0.65, WarmGreen = 0.20, WarmBlue = 0.29
        },
        new()
        {
            Name = "Starfield", UseStarTileSize = true, ParallaxNumerator = 3, Salt = 0x082EFA98EC4E6C89UL,
            StarCellSize = 112, StarProbability = 0.30, StarMinRadius = 0.8, StarMaxRadius = 1.8,
            StarMinBrightness = 0.35, StarMaxBrightness = 0.65
        },
        new()
        {
            Name = "ForegroundHaze", HideOnLowQuality = true, ParallaxNumerator = 115, Salt = 0x452821E638D01377UL,
            NoiseScale = 0.00055, WarpScale = 0.00024, WarpStrength = 950,
            DensityThreshold = 0.46, Opacity = 0.09,
            ColdRed = 0.24, ColdGreen = 0.37, ColdBlue = 0.44,
            WarmRed = 0.43, WarmGreen = 0.29, WarmBlue = 0.40
        },
        new() { Name = "Celestials", IsCelestial = true },
        new()
        {
            Name = "ForegroundStars", UseStarTileSize = true, ParallaxNumerator = 90, Salt = 0xBE5466CF34E90C6CUL,
            StarCellSize = 160, StarProbability = 0.25, StarMinRadius = 1.2, StarMaxRadius = 2.6,
            StarMinBrightness = 0.50, StarMaxBrightness = 0.85
        },
    ];

    public const int BaseCanvasLayer = -100;
    public const float CelestialResidentMargin = 512;
    public const float CelestialCacheMargin = 1024;
    private static SpaceLayerOrder? _default;
    public static SpaceLayerOrder Default
    {
        get
        {
            if (_default == null || _default.CelestialParallaxFactor != GameConfig.CelestialParallaxFactor)
                _default = new SpaceLayerOrder(DefaultLayers);
            return _default;
        }
    }

    private readonly SpaceLayer[] _layers;
    private readonly SpaceLayer[] _backgrounds;
    private readonly int[] _backgroundCanvasLayers;

    public ReadOnlySpan<SpaceLayer> BackToFront => _layers;
    public int BackgroundLayerCount => _backgrounds.Length;
    public int? CelestialCanvasLayer { get; }
    public float CelestialParallaxFactor { get; }
    public SpaceLayer GetBackgroundLayer(int index) => _backgrounds[index];
    public int BackgroundCanvasLayerFor(int index) => _backgroundCanvasLayers[index];

    public SpaceLayerOrder(params SpaceLayer[] layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        if (BaseCanvasLayer + layers.Length >= 0)
            throw new ArgumentException("Space layers must stay behind gameplay.", nameof(layers));
        _layers = (SpaceLayer[])layers.Clone();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var backgroundCount = 0;
        for (var i = 0; i < _layers.Length; i++)
        {
            var layer = _layers[i];
            if (layer == null || string.IsNullOrWhiteSpace(layer.Name) || layer.Name == "SpaceBackdrop" ||
                layer.Name.IndexOfAny(['/', ':', '@', '.', '"', '%']) >= 0 || !names.Add(layer.Name))
                throw new ArgumentException("Space layers require unique, valid node names.", nameof(layers));
            if (layer.IsCelestial)
            {
                if (CelestialCanvasLayer != null)
                    throw new ArgumentException("Only one celestial layer is supported.", nameof(layers));
                CelestialCanvasLayer = BaseCanvasLayer + 1 + i;
                CelestialParallaxFactor = GameConfig.CelestialParallaxFactor;
            }
            else
            {
                if (layer.Opaque && i != 0)
                    throw new ArgumentException("An opaque background must be the first layer.", nameof(layers));
                backgroundCount++;
            }
        }
        _backgrounds = new SpaceLayer[backgroundCount];
        _backgroundCanvasLayers = new int[backgroundCount];
        var index = 0;
        for (var i = 0; i < _layers.Length; i++)
        {
            if (_layers[i].IsCelestial) continue;
            _backgrounds[index] = _layers[i];
            _backgroundCanvasLayers[index++] = BaseCanvasLayer + 1 + i;
        }
    }
}
