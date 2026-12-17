using Godot;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Tests.SensorSystem;

public sealed class StationHubIndicatorGeometryTests
{
    [Test]
    public void TrianglePointsDownAtVisibleHubsAndVanishesOutsideViewport()
    {
        var viewport = new Rect2(0, 0, 100, 100);
        Span<Vector2> points = stackalloc Vector2[3];
        var hub = new Vector2(40, 50);
        Assert.That(StationHubIndicatorGeometry.WriteTriangle(hub, viewport, points), Is.True);
        Assert.That(points[2], Is.EqualTo(hub));
        Assert.That(points[0].Y, Is.LessThan(hub.Y));
        Assert.That(points[1].Y, Is.LessThan(hub.Y));
        Assert.That(points[0].X + points[1].X, Is.EqualTo(2 * hub.X));

        Vector2[] outside = [new(-1, 50), new(101, 50), new(50, -1), new(50, 101)];
        foreach (var point in outside)
            Assert.That(StationHubIndicatorGeometry.WriteTriangle(point, viewport, points), Is.False, point.ToString());
    }
}
