using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Tests.SensorSystem;

public sealed class SensorIndicatorGeometryTests
{
    [Test]
    public void ShipColorsMatchRadarForAllRelations()
    {
        Assert.That(ShipRelationPalette.For(ShipRelation.Hostile), Is.EqualTo(new Color(1f, .25f, .25f)));
        Assert.That(ShipRelationPalette.For(ShipRelation.Allied), Is.EqualTo(new Color(.5f, .8f, 1f)));
        Assert.That(ShipRelationPalette.For(ShipRelation.Neutral), Is.EqualTo(new Color(1f, .6f, .15f)));
    }

    [Test]
    public void OnlyHostilesKeepThinBracketsWhenNotSelected()
    {
        Assert.That(TargetIndicatorGeometry.ShipBracketWidth(ShipRelation.Hostile, false), Is.EqualTo(1));
        Assert.That(TargetIndicatorGeometry.ShipBracketWidth(ShipRelation.Allied, false), Is.Zero);
        Assert.That(TargetIndicatorGeometry.ShipBracketWidth(ShipRelation.Neutral, false), Is.Zero);
        foreach (var relation in Enum.GetValues<ShipRelation>())
            Assert.That(TargetIndicatorGeometry.ShipBracketWidth(relation, true), Is.EqualTo(2));
    }

    [TestCase(2000, 300)]
    [TestCase(-1000, 300)]
    [TestCase(400, -1000)]
    [TestCase(400, 2000)]
    [TestCase(2000, 2000)]
    [TestCase(-2000, -2000)]
    public void EdgeTrianglesStayInsetAndPointTowardTarget(float x, float y)
    {
        var viewport = new Rect2(0, 0, 800, 600);
        var target = new Vector2(x, y);
        Span<Vector2> points = stackalloc Vector2[3];
        TargetIndicatorGeometry.WriteTriangle(target, viewport, true, points);
        var center = viewport.GetCenter();
        var towardTarget = (target - center).Normalized();
        var towardTip = (points[0] - center).Normalized();
        var direction = (points[0] - (points[1] + points[2]) * .5f).Normalized();
        Assert.That(towardTip.Dot(towardTarget), Is.EqualTo(1).Within(.00001));
        Assert.That(direction.Dot(towardTarget), Is.EqualTo(1).Within(.00001));
        foreach (var point in points) Assert.That(viewport.Grow(-8).HasPoint(point), Is.True);
    }

    [Test]
    public void SelectedTriangleIsLargerWithoutMovingItsTip()
    {
        var viewport = new Rect2(0, 0, 800, 600);
        Span<Vector2> normal = stackalloc Vector2[3];
        Span<Vector2> selected = stackalloc Vector2[3];
        TargetIndicatorGeometry.WriteTriangle(new(1000, 300), viewport, false, normal);
        TargetIndicatorGeometry.WriteTriangle(new(1000, 300), viewport, true, selected);
        Assert.That(selected[0], Is.EqualTo(normal[0]));
        Assert.That(selected[1].DistanceTo(selected[2]), Is.GreaterThan(normal[1].DistanceTo(normal[2])));
    }

    [Test]
    public void RotatedZoomedSpriteBoundsRemainVisibleUntilWholeSpriteLeavesScreen()
    {
        var viewport = new Rect2(0, 0, 800, 600);
        var sprite = new Rect2(-20, -10, 40, 20);
        Span<Vector2> corners = stackalloc Vector2[4];
        var transform = new Transform2D(Mathf.Pi / 2, new(2, 2), 0, new(810, 300));
        var bounds = TargetIndicatorGeometry.ProjectBounds(sprite, transform, corners);
        Assert.That(viewport.Intersects(bounds, true), Is.True);
        Assert.That(bounds.Size.X, Is.EqualTo(40).Within(.001));
        Assert.That(bounds.Size.Y, Is.EqualTo(80).Within(.001));
        transform.Origin = new(830, 300);
        bounds = TargetIndicatorGeometry.ProjectBounds(sprite, transform, corners);
        Assert.That(viewport.Intersects(bounds, true), Is.False);
    }
}
