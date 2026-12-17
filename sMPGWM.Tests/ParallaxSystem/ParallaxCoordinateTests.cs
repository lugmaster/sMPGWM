using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class ParallaxCoordinateTests
{
    [TestCase(0, 1)]
    [TestCase(4, 115)]
    [TestCase(5, 90)]
    public void CloudHazeAndStarSamplingRetainConfiguredSpeedAcrossRebases(int layer, int numerator)
    {
        var config = ParallaxTestLayers.Config();
        ParallaxMotion.SplitLayerCoordinate(config, 0, 1000, layer, out var tile, out var offset);
        Assert.That(tile * config.TileWorldSizeForLayer(layer) + offset, Is.EqualTo(1000d * numerator / 100).Within(1e-9));

        ParallaxMotion.SplitLayerCoordinate(config, 1_000_000_000_000, 1234.125, layer, out var beforeTile, out var beforeOffset);
        ParallaxMotion.SplitLayerCoordinate(config, 1_000_000_001_000, 234.125, layer, out var afterTile, out var afterOffset);

        Assert.Multiple(() =>
        {
            Assert.That(afterTile, Is.EqualTo(beforeTile));
            Assert.That(afterOffset, Is.EqualTo(beforeOffset).Within(1e-9));
        });
    }

    [Test]
    public void NegativeCoordinatesUseFloorAndKeepOffsetInsideTile()
    {
        const double position = -.25;
        var config = ParallaxTestLayers.Config();
        ParallaxMotion.SplitLayerCoordinate(config, 0, position, 0, out var tile, out var offset);
        var expected = position * 0.01;

        Assert.Multiple(() =>
        {
            Assert.That(tile, Is.EqualTo((long)Math.Floor(expected / config.TileWorldSize)));
            Assert.That(offset, Is.GreaterThanOrEqualTo(0).And.LessThan(config.TileWorldSize));
            Assert.That(tile * config.TileWorldSize + offset, Is.EqualTo(expected).Within(1e-9));
        });
    }

    [TestCase(1_000_000_000_000L)]
    [TestCase(-1_000_000_000_000L)]
    public void LargeOriginsRetainSmallLocalCameraDisplacement(long origin)
    {
        var config = ParallaxTestLayers.Config();
        ParallaxMotion.SplitLayerCoordinate(config, origin, 0, 2, out var firstTile, out var firstOffset);
        ParallaxMotion.SplitLayerCoordinate(config, origin, 0.125, 2, out var nextTile, out var nextOffset);

        var displacement = (nextTile - firstTile) * config.TileWorldSize + nextOffset - firstOffset;
        Assert.That(displacement, Is.EqualTo(0.00375).Within(1e-9));
    }

    [Test]
    public void InvalidCoordinatesAreRejectedInsteadOfWrapping()
    {
        var config = ParallaxTestLayers.Config();
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ParallaxMotion.SplitLayerCoordinate(config, 0, double.NaN, 0, out _, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ParallaxMotion.SplitLayerCoordinate(config, long.MaxValue, 0, 4, out _, out _));
    }
}
