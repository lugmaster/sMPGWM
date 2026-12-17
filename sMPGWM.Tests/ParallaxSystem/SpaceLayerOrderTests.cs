using System.Reflection;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class SpaceLayerOrderTests
{
    [Test]
    public void CelestialPercentIsFiniteAndRangesFromOneToOneHundred()
    {
        Assert.That(GameConfig.ParseCelestialParallaxPercent(1), Is.EqualTo(.01f));
        Assert.That(GameConfig.ParseCelestialParallaxPercent(100), Is.EqualTo(1f));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCelestialParallaxPercent(double.NaN));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCelestialParallaxPercent(.99));
        Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCelestialParallaxPercent(100.001));
    }

    [Test]
    [NonParallelizable]
    public void DefaultOrderRefreshesAfterConfigurationChangesWithoutMutatingExistingOrders()
    {
        var property = typeof(GameConfig).GetProperty(nameof(GameConfig.CelestialParallaxFactor), BindingFlags.Public | BindingFlags.Static)!;
        var previous = GameConfig.CelestialParallaxFactor;
        try
        {
            property.SetValue(null, 0.25f);
            var first = SpaceLayerOrder.Default;
            Assert.That(first.CelestialParallaxFactor, Is.EqualTo(0.25f));
            Assert.That(SpaceLayerOrder.Default, Is.SameAs(first));

            property.SetValue(null, 0.75f);
            var second = SpaceLayerOrder.Default;
            Assert.That(second.CelestialParallaxFactor, Is.EqualTo(0.75f));
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(first.CelestialParallaxFactor, Is.EqualTo(0.25f));
        }
        finally { property.SetValue(null, previous); }
    }

    [Test]
    public void CelestialsOccupyTheirOwnCanvasBetweenBackgroundsAndOrderIsImmutable()
    {
        var rear = ParallaxTestLayers.Cloud("Cloud", 2, 10);
        var front = ParallaxTestLayers.Stars("Stars", 90, 20);
        var entries = new[] { rear, ParallaxTestLayers.Celestials, front };
        var order = new SpaceLayerOrder(entries);
        Array.Reverse(entries);
        Assert.That(order.BackgroundLayerCount, Is.EqualTo(2));
        Assert.That(order.GetBackgroundLayer(0), Is.SameAs(rear));
        Assert.That(order.BackToFront[2], Is.SameAs(front));
        Assert.That(order.BackgroundCanvasLayerFor(0), Is.EqualTo(SpaceLayerOrder.BaseCanvasLayer + 1));
        Assert.That(order.CelestialCanvasLayer, Is.EqualTo(SpaceLayerOrder.BaseCanvasLayer + 2));
        Assert.That(order.BackgroundCanvasLayerFor(1), Is.EqualTo(SpaceLayerOrder.BaseCanvasLayer + 3));
    }

    [Test]
    public void LayerNamesMustBeUniqueAndAvailable()
    {
        Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(ParallaxTestLayers.Stars(" ", 3, 42)));
        Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(ParallaxTestLayers.Stars("SpaceBackdrop", 3, 42)));
        Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(
            ParallaxTestLayers.Stars("Duplicate", 3, 42), ParallaxTestLayers.Cloud("Duplicate", 2, 43)));
    }

    [Test]
    public void CelestialsCannotBeRepeatedOrHiddenByOpaqueBackgrounds()
    {
        Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(
            ParallaxTestLayers.Celestials, new SpaceLayer { Name = "OtherCelestials", IsCelestial = true }));
        Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(
            ParallaxTestLayers.Celestials, ParallaxTestLayers.Cloud("Opaque", 1, 11, opaque: true)));
    }

    [Test]
    public void LayerCountCannotReachGameplayCanvas()
    {
        var entries = new SpaceLayer[-SpaceLayerOrder.BaseCanvasLayer];
        for (var index = 0; index < entries.Length; index++)
            entries[index] = ParallaxTestLayers.Stars("Stars" + index, 3, (ulong)index);

        Assert.That(new SpaceLayerOrder(entries[..^1]).BackgroundCanvasLayerFor(entries.Length - 2), Is.EqualTo(-1));
        Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(entries));
    }
}
