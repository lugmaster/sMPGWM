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
    public void BakedFieldsDependOnSeedAndLocationButNotVisitOrder()
    {
        var config = ParallaxTestLayers.Config();
        var first = Bake(config, 42, 2, 0, 0);
        Assert.That(Bake(config, 999, 2, 0, 0), Is.Not.EqualTo(first));
        Assert.That(Bake(config, 42, 2, 7, -11), Is.Not.EqualTo(first));
        Assert.That(Bake(ParallaxTestLayers.Config(), 42, 2, 0, 0), Is.EqualTo(first));
    }

    [TestCase(0, -1, 0, false)]
    [TestCase(2, -500_000_000, 400_000_000, false)]
    [TestCase(3, -1, 0, true)]
    [TestCase(4, -17, 23, false)]
    [TestCase(5, 12, -5, false)]
    public void NeighboringTilesShareGuttersAndUsePremultipliedAlpha(int layer, long tileX, long tileY, bool detail)
    {
        var config = ParallaxTestLayers.Config();
        var resolution = detail ? config.DetailResolution : config.CoarseResolution;
        var center = ParallaxMotion.BakeTile(config, 42, layer, tileX, tileY, resolution, CancellationToken.None);
        var right = ParallaxMotion.BakeTile(config, 42, layer, tileX + 1, tileY, resolution, CancellationToken.None);
        var bottom = ParallaxMotion.BakeTile(config, 42, layer, tileX, tileY + 1, resolution, CancellationToken.None);
        var size = resolution + config.GutterPixels * 2;

        for (var pixel = 0; pixel < center.Length; pixel += 4)
        {
            var alpha = center[pixel + 3];
            if (center[pixel] > alpha || center[pixel + 1] > alpha || center[pixel + 2] > alpha)
                Assert.Fail($"Color exceeds alpha at ({pixel / 4 % size}, {pixel / 4 / size})");
        }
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
        if (!first.AsSpan(firstOffset, 4).SequenceEqual(second.AsSpan(secondOffset, 4)))
            Assert.Fail($"Gutter mismatch at ({firstX}, {firstY}) versus ({secondX}, {secondY})");
    }
}
