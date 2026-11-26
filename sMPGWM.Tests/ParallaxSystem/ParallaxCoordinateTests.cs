using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class ParallaxCoordinateTests
{
    [TestCase(0, 1)]
    [TestCase(1, 2)]
    [TestCase(2, 3)]
    [TestCase(3, 3)]
    [TestCase(4, 115)]
    [TestCase(5, 90)]
    public void EachLayerUsesItsConfiguredParallaxFraction(int layer, int numerator)
    {
        var config = ParallaxTestLayers.Config();
        ParallaxMotion.SplitLayerCoordinate(config, 0, 1000, layer, out var tile, out var offset);

        Assert.That(tile * config.TileWorldSizeForLayer(layer) + offset, Is.EqualTo(1000d * numerator / 100).Within(1e-9));
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    [TestCase(5)]
    public void RebasingPreservesTheSameAbsoluteSamplingPosition(int layer)
    {
        var config = ParallaxTestLayers.Config();
        ParallaxMotion.SplitLayerCoordinate(config, 1_000_000_000_000, 1234.125, layer, out var beforeTile, out var beforeOffset);
        ParallaxMotion.SplitLayerCoordinate(config, 1_000_000_001_000, 234.125, layer, out var afterTile, out var afterOffset);

        Assert.Multiple(() =>
        {
            Assert.That(afterTile, Is.EqualTo(beforeTile));
            Assert.That(afterOffset, Is.EqualTo(beforeOffset).Within(1e-9));
        });
    }

    [TestCase(-0.25)]
    [TestCase(-2048.25)]
    [TestCase(-40_960)]
    public void NegativeCoordinatesUseFloorAndKeepOffsetInsideTile(double position)
    {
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

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void NonFiniteCoordinatesAreRejected(double position)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ParallaxMotion.SplitLayerCoordinate(ParallaxTestLayers.Config(), 0, position, 0, out _, out _));
    }

    [Test]
    public void UnsupportedAbsoluteRangeIsRejectedInsteadOfWrapping()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            ParallaxMotion.SplitLayerCoordinate(ParallaxTestLayers.Config(), long.MaxValue, 0, 4, out _, out _));
    }
}
