using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class ParallaxBakingTests
{
    [Test]
    public void ReorderingAndRemovingNeighborsPreservesTheRecipesPixels()
    {
        var cloud = ParallaxTestLayers.Cloud("Cloud", 2, 17);
        var stars = ParallaxTestLayers.Stars("Stars", 80, 29);
        var original = new ParallaxMotionConfig { LayerOrder = new SpaceLayerOrder(cloud, ParallaxTestLayers.Celestials, stars) };
        var reordered = new ParallaxMotionConfig { LayerOrder = new SpaceLayerOrder(stars, cloud, ParallaxTestLayers.Celestials) };
        var solo = new ParallaxMotionConfig { LayerOrder = new SpaceLayerOrder(stars) };

        Assert.That(Bake(reordered, 42, 1, -3, 7), Is.EqualTo(Bake(original, 42, 0, -3, 7)));
        var expected = Bake(original, 42, 1, -3, 7);
        Assert.That(Bake(reordered, 42, 0, -3, 7), Is.EqualTo(expected));
        Assert.That(Bake(solo, 42, 0, -3, 7), Is.EqualTo(expected));
    }

    [Test]
    public void AdditionalNamedLayersBeyondTheOriginalSixCanBakeWithoutRendererRegistration()
    {
        var layers = new SpaceLayer[8];
        for (var index = 0; index < layers.Length; index++)
            layers[index] = ParallaxTestLayers.Stars("AddedStars" + index, 10 + index, (ulong)(100 + index));
        var extended = new ParallaxMotionConfig { LayerOrder = new SpaceLayerOrder(layers) };
        var solo = new ParallaxMotionConfig { LayerOrder = new SpaceLayerOrder(layers[^1]) };
        var pixels = Bake(extended, 42, 7, 0, 0);

        Assert.That(pixels, Is.EqualTo(Bake(solo, 42, 0, 0, 0)));
        var hasVisiblePixels = false;
        for (var index = 3; index < pixels.Length; index += 4)
            hasVisiblePixels |= pixels[index] != 0;
        Assert.That(hasVisiblePixels, Is.True);
    }

    [Test]
    public void VisitingOtherTilesDoesNotChangeRegeneratedContent()
    {
        var config = ParallaxTestLayers.Config();
        var first = Bake(config, 42, 2, -7, 11);
        Bake(config, 42, 2, 101, -900);
        Bake(config, 999, 1, -7, 11);
        var regenerated = Bake(ParallaxTestLayers.Config(), 42, 2, -7, 11);

        Assert.That(regenerated, Is.EqualTo(first));
    }

    [Test]
    public void DifferentSeedsAndLocationsProduceDifferentFields()
    {
        var config = ParallaxTestLayers.Config();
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
    [TestCase(5, -1, 0, false)]
    [TestCase(5, 12, -5, true)]
    public void NeighboringTilesBakeIdenticalOverlappingSamples(int layer, long tileX, long tileY, bool detail)
    {
        var config = ParallaxTestLayers.Config();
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
        var config = ParallaxTestLayers.Config();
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
        var config = ParallaxTestLayers.Config();
        for (var layer = 0; layer < config.LayerCount; layer++)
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
        var config = ParallaxTestLayers.Config();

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
