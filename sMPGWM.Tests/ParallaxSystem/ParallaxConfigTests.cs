using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class ParallaxConfigTests
{
    [Test]
    public void DefaultConfigurationIsValidAndRepeatablyIdentified()
    {
        var first = new ParallaxMotionConfig();
        var second = new ParallaxMotionConfig();

        Assert.DoesNotThrow(first.Validate);
        Assert.That(first.AppearanceFingerprint, Is.EqualTo(second.AppearanceFingerprint));
    }

    [Test]
    public void QualityPresetsPreserveFieldIdentityAndHaveValidBudgets()
    {
        var presets = new[] { ParallaxMotionConfig.Low(), ParallaxMotionConfig.Medium(), ParallaxMotionConfig.High() };
        var expected = presets[0].AppearanceFingerprint;
        foreach (var preset in presets)
        {
            Assert.DoesNotThrow(preset.Validate);
            Assert.That(preset.AppearanceFingerprint, Is.EqualTo(expected));
        }
    }

    [Test]
    public void CacheCapacityAndBakeResolutionDoNotChangeFieldIdentity()
    {
        var normal = new ParallaxMotionConfig();
        var reduced = new ParallaxMotionConfig { DetailResolution = 128, MaxResidentTiles = 96 };

        Assert.DoesNotThrow(reduced.Validate);
        Assert.That(reduced.AppearanceFingerprint, Is.EqualTo(normal.AppearanceFingerprint));
    }

    [Test]
    public void GenerationVersionChangesFieldIdentity()
    {
        var normal = new ParallaxMotionConfig();
        var changed = new ParallaxMotionConfig { GeneratorVersion = normal.GeneratorVersion + 1 };

        Assert.That(changed.AppearanceFingerprint, Is.Not.EqualTo(normal.AppearanceFingerprint));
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
