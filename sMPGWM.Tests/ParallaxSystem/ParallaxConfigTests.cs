using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class ParallaxConfigTests
{
    [Test]
    public void QualityAndCacheBudgetsPreserveFieldIdentityUntilTheGeneratorChanges()
    {
        var normal = new ParallaxMotionConfig();
        normal.Validate();
        var reduced = new ParallaxMotionConfig { DetailResolution = 128, MaxResidentTiles = 96 };
        foreach (var preset in new[] { ParallaxMotionConfig.Low(), ParallaxMotionConfig.Medium(), ParallaxMotionConfig.High(), reduced })
        {
            preset.Validate();
            Assert.That(preset.AppearanceFingerprint, Is.EqualTo(normal.AppearanceFingerprint));
        }
        var changed = new ParallaxMotionConfig { GeneratorVersion = normal.GeneratorVersion + 1 };
        Assert.That(changed.AppearanceFingerprint, Is.Not.EqualTo(normal.AppearanceFingerprint));
    }

    [Test]
    public void QualityAndTileSizeFollowRecipeFlagsInsteadOfNamesOrIndices()
    {
        var cloud = ParallaxTestLayers.Cloud("OptionalCloud", 2, 123, hideOnLow: true);
        var stars = ParallaxTestLayers.Stars("NewStars", 70, 456);
        var order = new SpaceLayerOrder(stars, ParallaxTestLayers.Celestials, cloud);
        var low = new ParallaxMotionConfig { LayerOrder = order, HazeEnabled = false };
        var normal = new ParallaxMotionConfig { LayerOrder = order };

        Assert.That(low.LayerCount, Is.EqualTo(2));
        Assert.That(low.IsLayerEnabled(0), Is.True);
        Assert.That(low.IsLayerEnabled(1), Is.False);
        Assert.That(normal.IsLayerEnabled(1), Is.True);
        Assert.That(low.TileWorldSizeForLayer(0), Is.EqualTo(low.StarTileWorldSize));
        Assert.That(low.TileWorldSizeForLayer(1), Is.EqualTo(low.TileWorldSize));
        Assert.That(low.AppearanceFingerprint, Is.EqualTo(normal.AppearanceFingerprint));
    }

    [Test]
    public void EmptyAndCelestialOnlyCataloguesHaveValidBackgroundConfiguration()
    {
        var orders = new[] { new SpaceLayerOrder(), new SpaceLayerOrder(ParallaxTestLayers.Celestials) };
        foreach (var order in orders)
        {
            var config = new ParallaxMotionConfig { LayerOrder = order };
            Assert.DoesNotThrow(config.Validate);
            Assert.That(config.LayerCount, Is.Zero);
        }
    }

    [Test]
    public void InvalidWorkAndTextureBoundsAreRejectedBeforeInitialization()
    {
        var invalid = new[]
        {
            new ParallaxMotionConfig { TileWorldSize = 0 },
            new ParallaxMotionConfig { StarTileWorldSize = 0 },
            new ParallaxMotionConfig { BaseRed = double.NaN },
            new ParallaxMotionConfig { CoarseResolution = 0 },
            new ParallaxMotionConfig { DetailResolution = 0 },
            new ParallaxMotionConfig { GutterPixels = 0 },
            new ParallaxMotionConfig { MaxResidentTiles = 0 },
            new ParallaxMotionConfig { MaxConcurrentBakes = 0 },
            new ParallaxMotionConfig { MaxUploadsPerFrame = 0 },
            new ParallaxMotionConfig { PrefetchTiles = -1 },
            new ParallaxMotionConfig { MaxCacheBytes = 0 },
            new ParallaxMotionConfig { MaxCoordinateTile = 0 },
            new ParallaxMotionConfig { ParallaxDenominator = 0 }
        };

        foreach (var config in invalid)
            Assert.Throws<ArgumentOutOfRangeException>(config.Validate);
    }
}
