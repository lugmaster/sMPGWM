using System.Reflection;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Tests.ParallaxSystem;

public sealed class SpaceLayerOrderTests
{
    [Test]
    public void EmptyOrderHasNoBackgroundOrCelestialLayers()
    {
        var order = new SpaceLayerOrder();

        Assert.That(order.BackToFront.Length, Is.Zero);
        Assert.That(order.BackgroundLayerCount, Is.Zero);
        Assert.That(order.CelestialCanvasLayer, Is.Null);
    }

    [Test]
    public void CelestialsCanBeTheOnlyLayer()
    {
        var order = new SpaceLayerOrder(ParallaxTestLayers.Celestials);

        Assert.That(order.BackgroundLayerCount, Is.Zero);
        Assert.That(order.CelestialCanvasLayer, Is.GreaterThan(SpaceLayerOrder.BaseCanvasLayer).And.LessThan(0));
        Assert.That(order.CelestialParallaxFactor, Is.EqualTo(GameConfig.CelestialParallaxFactor));
    }

    [Test]
    public void CelestialProjectionUsesSharedGameConfiguration()
    {
        var order = new SpaceLayerOrder(new SpaceLayer { Name = "Celestials", IsCelestial = true, ParallaxNumerator = 17 });
        Assert.That(order.CelestialParallaxFactor, Is.EqualTo(GameConfig.CelestialParallaxFactor));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    [TestCase(-1)]
    [TestCase(0)]
    [TestCase(0.40)]
    [TestCase(0.99)]
    [TestCase(100.001)]
    public void CelestialConfigurationRejectsUnsupportedFactors(double value)
        => Assert.Throws<InvalidOperationException>(() => GameConfig.ParseCelestialParallaxPercent(value));

    [TestCase(1)]
    [TestCase(40)]
    [TestCase(100)]
    public void CelestialConfigurationAcceptsSupportedFactors(double value)
        => Assert.That(GameConfig.ParseCelestialParallaxPercent(value), Is.EqualTo((float)(value / 100)));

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

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void CelestialsCanMoveBeforeBetweenOrAfterTransparentBackgrounds(int destination)
    {
        var rear = ParallaxTestLayers.Cloud("Cloud", 2, 10);
        var front = ParallaxTestLayers.Stars("Stars", 90, 20);
        var entries = new SpaceLayer[3];
        entries[destination] = ParallaxTestLayers.Celestials;
        entries[destination == 0 ? 1 : 0] = rear;
        entries[destination == 2 ? 1 : 2] = front;
        var order = new SpaceLayerOrder(entries);

        Assert.That(order.GetBackgroundLayer(0), Is.SameAs(rear));
        Assert.That(order.GetBackgroundLayer(1), Is.SameAs(front));
        var previous = SpaceLayerOrder.BaseCanvasLayer;
        var background = 0;
        foreach (var entry in order.BackToFront)
        {
            var canvas = entry.IsCelestial ? order.CelestialCanvasLayer!.Value : order.BackgroundCanvasLayerFor(background++);
            Assert.That(canvas, Is.GreaterThan(previous).And.LessThan(0), entry.Name);
            previous = canvas;
        }
    }

    [Test]
    public void NewNamedBackgroundNeedsNoRegisteredIdentityAndInputArrayCannotChangeOrder()
    {
        var added = ParallaxTestLayers.Stars("NewDustLayer", 72, 1234);
        var entries = new[] { added };
        var order = new SpaceLayerOrder(entries);
        entries[0] = ParallaxTestLayers.Celestials;

        Assert.That(order.BackgroundLayerCount, Is.EqualTo(1));
        Assert.That(order.GetBackgroundLayer(0), Is.SameAs(added));
        Assert.That(order.BackToFront[0], Is.SameAs(added));
        Assert.That(order.CelestialCanvasLayer, Is.Null);
    }

    [Test]
    public void OmittedEntriesDoNotLeaveCanvasGapsOrRequireDeepSpace()
    {
        var stars = ParallaxTestLayers.Stars("SoloStars", 3, 42);
        var order = new SpaceLayerOrder(stars);

        Assert.That(order.BackgroundLayerCount, Is.EqualTo(1));
        Assert.That(order.BackgroundCanvasLayerFor(0), Is.EqualTo(SpaceLayerOrder.BaseCanvasLayer + 1));
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase("SpaceBackdrop")]
    public void MissingOrReservedNamesAreRejected(string name)
        => Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(ParallaxTestLayers.Stars(name, 3, 42)));

    [Test]
    public void DuplicateNamesAreRejected()
        => Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(
            ParallaxTestLayers.Stars("Duplicate", 3, 42), ParallaxTestLayers.Cloud("Duplicate", 2, 43)));

    [Test]
    public void MultipleCelestialEntriesAreRejected()
        => Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(
            ParallaxTestLayers.Celestials, new SpaceLayer { Name = "OtherCelestials", IsCelestial = true }));

    [Test]
    public void OpaqueBackgroundCannotCoverAnEarlierLayer()
        => Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(
            ParallaxTestLayers.Celestials, ParallaxTestLayers.Cloud("Opaque", 1, 11, opaque: true)));

    [Test]
    public void LayerCountCannotReachGameplayCanvas()
    {
        var entries = new SpaceLayer[-SpaceLayerOrder.BaseCanvasLayer];
        for (var index = 0; index < entries.Length; index++)
            entries[index] = ParallaxTestLayers.Stars("Stars" + index, 3, (ulong)index);

        Assert.Throws<ArgumentException>(() => new SpaceLayerOrder(entries));
    }
}
