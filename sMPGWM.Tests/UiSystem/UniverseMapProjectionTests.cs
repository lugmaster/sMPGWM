using Godot;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

namespace sMPGWM.Tests.UiSystem;

public sealed class UniverseMapProjectionTests
{
    [Test]
    public void FitsEntireTallUniverseWithEqualScaleOnBothAxes()
    {
        var projection = new UniverseMapProjection(new Rect2(0, 0, 275000, 343000), new Vector2(580, 420), 18);
        var first = projection.Project(Vector2.Zero);
        var last = projection.Project(new Vector2(275000, 343000));
        Assert.That(first.Y, Is.EqualTo(18).Within(.001));
        Assert.That(last.Y, Is.EqualTo(402).Within(.001));
        Assert.That(first.X, Is.GreaterThan(18));
        Assert.That(last.X, Is.LessThan(562));
        Assert.That((first.X + last.X) * .5f, Is.EqualTo(290).Within(.001));
        Assert.That((last.X - first.X) / (last.Y - first.Y), Is.EqualTo(275000f / 343000).Within(.00001));
    }

    [Test]
    public void NegativeCoordinatesAndPlayersBeyondUniverseRemainInFrame()
    {
        var bounds = new Rect2(0, 0, 1000, 2000).Expand(new Vector2(-3000, 4000));
        var projection = new UniverseMapProjection(bounds, new Vector2(580, 420), 18);
        var player = projection.Project(new Vector2(-3000, 4000));
        var origin = projection.Project(Vector2.Zero);
        Assert.That(player.X, Is.GreaterThanOrEqualTo(18));
        Assert.That(player.Y, Is.LessThanOrEqualTo(402));
        Assert.That(player.X, Is.LessThan(origin.X));
        Assert.That(player.Y, Is.GreaterThan(origin.Y));
    }

    [Test]
    public void EmptyUniverseIsRejectedBeforeProjection()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new UniverseMapProjection(new Rect2(), new Vector2(580, 420), 18));
    }
}
