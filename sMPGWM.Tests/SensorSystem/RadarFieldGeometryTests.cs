using Godot;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Tests.SensorSystem;

public sealed class RadarFieldGeometryTests
{
    [TestCase(0, 0, 50)]
    [TestCase(0, 0, 200)]
    [TestCase(110, 0, 50)]
    [TestCase(-80, -60, 120)]
    [TestCase(0, 110, 50)]
    [TestCase(60, -80, 1)]
    public void FilledFieldAreaStaysInsideBothRadarAndField(double x, double y, double radius)
    {
        var radarCenter = new Vector2(130, 120);
        var fieldCenter = radarCenter + new Vector2((float)x, (float)y);
        Span<Vector2> points = stackalloc Vector2[RadarFieldGeometry.Capacity];
        var count = RadarFieldGeometry.IntersectDiscs(radarCenter, 100, fieldCenter, radius, points);
        Assert.That(count, Is.InRange(3, points.Length));
        var twiceArea = 0d;
        for (var i = 0; i < count; i++)
        {
            Assert.That(points[i].DistanceTo(radarCenter), Is.LessThanOrEqualTo(100.0001));
            Assert.That(points[i].DistanceTo(fieldCenter), Is.LessThanOrEqualTo(radius + .0001));
            twiceArea += points[i].Cross(points[(i + 1) % count]);
        }
        Assert.That(twiceArea, Is.GreaterThan(0));
    }

    [TestCase(150)]
    [TestCase(151)]
    public void DistantOrTangentFieldsHaveNoVisibleArea(float x)
    {
        Span<Vector2> points = stackalloc Vector2[RadarFieldGeometry.Capacity];
        Assert.That(RadarFieldGeometry.IntersectDiscs(Vector2.Zero, 100, new(x, 0), 50, points), Is.Zero);
    }

    [Test]
    public void FieldCoveringRadarFillsTheWholeRadar()
    {
        Span<Vector2> points = stackalloc Vector2[RadarFieldGeometry.Capacity];
        var count = RadarFieldGeometry.IntersectDiscs(Vector2.Zero, 100, new(10, 20), 200, points);
        Assert.That(count, Is.EqualTo(RadarFieldGeometry.Segments));
        foreach (var point in points[..count]) Assert.That(point.Length(), Is.EqualTo(100).Within(.0001));
    }
}
