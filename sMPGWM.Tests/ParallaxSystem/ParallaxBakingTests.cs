using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class ParallaxBakingTests
{
    [Test]
    public void VisitingOtherTilesDoesNotChangeRegeneratedContent()
    {
        var config = new ParallaxMotionConfig();
        var first = Bake(config, 42, 2, -7, 11);
        Bake(config, 42, 2, 101, -900);
        Bake(config, 999, 1, -7, 11);
        var regenerated = Bake(new ParallaxMotionConfig(), 42, 2, -7, 11);

        Assert.That(regenerated, Is.EqualTo(first));
    }

    [Test]
    public void DifferentSeedsAndLocationsProduceDifferentFields()
    {
        var config = new ParallaxMotionConfig();
        var first = Bake(config, 42, 2, 0, 0);

        Assert.Multiple(() =>
        {
            Assert.That(Bake(config, 999, 2, 0, 0), Is.Not.EqualTo(first));
            Assert.That(Bake(config, 42, 2, 7, -11), Is.Not.EqualTo(first));
        });
    }

    [TestCase(0, -1, 0, false)]
    [TestCase(1, -1, -1, false)]
    [TestCase(2, 0, 0, false)]
    [TestCase(3, 12, -5, false)]
    [TestCase(4, -17, 23, false)]
    [TestCase(3, -1, 0, true)]
    [TestCase(3, 12, -5, true)]
    public void NeighboringTilesBakeIdenticalOverlappingSamples(int layer, long tileX, long tileY, bool detail)
    {
        var config = new ParallaxMotionConfig();
        var resolution = detail ? config.DetailResolution : config.CoarseResolution;
        var center = ParallaxMotion.BakeTile(config, 42, layer, tileX, tileY, resolution, CancellationToken.None);
        var right = ParallaxMotion.BakeTile(config, 42, layer, tileX + 1, tileY, resolution, CancellationToken.None);
        var bottom = ParallaxMotion.BakeTile(config, 42, layer, tileX, tileY + 1, resolution, CancellationToken.None);
        var size = resolution + config.GutterPixels * 2;

        for (var axis = 0; axis < size; axis++)
        {
            for (var overlap = 0; overlap < config.GutterPixels * 2; overlap++)
            {
                AssertPixelEqual(center, resolution + overlap, axis, right, overlap, axis, size);
                AssertPixelEqual(center, axis, resolution + overlap, bottom, axis, overlap, size);
            }
        }
    }

    [Test]
    public void LargeNegativeTileCoordinatesStillShareTheirGutters()
    {
        var config = new ParallaxMotionConfig();
        var left = Bake(config, 42, 2, -500_000_000, 400_000_000);
        var right = Bake(config, 42, 2, -499_999_999, 400_000_000);
        var resolution = config.CoarseResolution;
        var size = resolution + config.GutterPixels * 2;

        for (var y = 0; y < size; y++)
            AssertPixelEqual(left, resolution, y, right, 0, y, size);
    }

    [Test]
    public void TilePixelsUsePremultipliedAlpha()
    {
        var config = new ParallaxMotionConfig();
        for (var layer = 0; layer < ParallaxMotionConfig.LayerCount; layer++)
        {
            var pixels = Bake(config, 42, layer, 0, 0);
            for (var index = 0; index < pixels.Length; index += 4)
            {
                var alpha = pixels[index + 3];
                Assert.That(pixels[index], Is.LessThanOrEqualTo(alpha), $"Red channel, layer {layer}");
                Assert.That(pixels[index + 1], Is.LessThanOrEqualTo(alpha), $"Green channel, layer {layer}");
                Assert.That(pixels[index + 2], Is.LessThanOrEqualTo(alpha), $"Blue channel, layer {layer}");
            }
        }
    }

    [Test]
    public void CancelledBakeDoesNotReturnPartialPixels()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var config = new ParallaxMotionConfig();

        Assert.Throws<OperationCanceledException>(() => ParallaxMotion.BakeTile(config, 42, 2, 0, 0,
            config.DetailResolution, cancellation.Token));
    }

    private static byte[] Bake(ParallaxMotionConfig config, ulong seed, int layer, long x, long y) =>
        ParallaxMotion.BakeTile(config, seed, layer, x, y, config.CoarseResolution, CancellationToken.None);

    private static void AssertPixelEqual(byte[] first, int firstX, int firstY,
        byte[] second, int secondX, int secondY, int size)
    {
        var firstOffset = (firstY * size + firstX) * 4;
        var secondOffset = (secondY * size + secondX) * 4;
        for (var channel = 0; channel < 4; channel++)
            Assert.That(second[secondOffset + channel], Is.EqualTo(first[firstOffset + channel]),
                $"Overlapping pixel ({firstX}, {firstY}) versus ({secondX}, {secondY}), channel {channel}");
    }
}
