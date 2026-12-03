using Godot;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Tests.SensorSystem;

public sealed class StationHubIndicatorGeometryTests
{
    [Test]
    public void TrianglePointsDownWithTipAtAuthoredPoint()
    {
        var points = new Vector2[3];
        var hub = new Vector2(40, 50);
        Assert.That(StationHubIndicatorGeometry.WriteTriangle(hub, new Rect2(0, 0, 100, 100), points), Is.True);
        Assert.That(points[2], Is.EqualTo(hub));
        Assert.That(points[0].Y, Is.LessThan(hub.Y));
        Assert.That(points[1].Y, Is.LessThan(hub.Y));
        Assert.That(points[0].X + points[1].X, Is.EqualTo(2 * hub.X));
    }

    [TestCase(-1, 50)]
    [TestCase(101, 50)]
    [TestCase(50, -1)]
    [TestCase(50, 101)]
    public void OffscreenHubsAreNotPinnedToEdge(float x, float y)
    {
        var points = new Vector2[3];
        Assert.That(StationHubIndicatorGeometry.WriteTriangle(new Vector2(x, y), new Rect2(0, 0, 100, 100), points), Is.False);
    }
}
