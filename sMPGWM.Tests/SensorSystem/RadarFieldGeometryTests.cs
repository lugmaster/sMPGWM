using Godot;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Tests.SensorSystem;

public sealed class RadarFieldGeometryTests
{
    [Test]
    public void ClippedFieldHasPositiveAreaInsideBothDiscsUntilTangency()
    {
        var radar = new Vector2(130, 120);
        Span<Vector2> points = stackalloc Vector2[RadarFieldGeometry.Capacity];
        (Vector2 Offset, double Radius)[] fields =
        [
            (Vector2.Zero, 50), (new(110, 0), 50), (new(-80, -60), 120),
            (new(0, 110), 50), (new(60, -80), 1)
        ];
        foreach (var (offset, radius) in fields)
        {
            var label = $"Offset {offset}, radius {radius}";
            var field = radar + offset;
            var count = RadarFieldGeometry.IntersectDiscs(radar, 100, field, radius, points);
            Assert.That(count, Is.InRange(3, points.Length), label);
            var twiceArea = 0d;
            for (var i = 0; i < count; i++)
            {
                Assert.That(points[i].DistanceTo(radar), Is.LessThanOrEqualTo(100.0001), label);
                Assert.That(points[i].DistanceTo(field), Is.LessThanOrEqualTo(radius + .0001), label);
                twiceArea += points[i].Cross(points[(i + 1) % count]);
            }
            Assert.That(twiceArea, Is.GreaterThan(0), label);
        }
        Assert.That(RadarFieldGeometry.IntersectDiscs(radar, 100, radar + new Vector2(150, 0), 50, points), Is.Zero);
        Assert.That(RadarFieldGeometry.IntersectDiscs(radar, 100, radar + new Vector2(151, 0), 50, points), Is.Zero);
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
