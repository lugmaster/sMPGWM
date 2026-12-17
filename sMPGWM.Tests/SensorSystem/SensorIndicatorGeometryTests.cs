using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Tests.SensorSystem;

public sealed class SensorIndicatorGeometryTests
{
    [Test]
    public void OnlyHostilesKeepThinBracketsWhenNotSelected()
    {
        Assert.That(TargetIndicatorGeometry.ShipBracketWidth(ShipRelation.Hostile, false), Is.EqualTo(1));
        Assert.That(TargetIndicatorGeometry.ShipBracketWidth(ShipRelation.Allied, false), Is.Zero);
        Assert.That(TargetIndicatorGeometry.ShipBracketWidth(ShipRelation.Neutral, false), Is.Zero);
        foreach (var relation in Enum.GetValues<ShipRelation>())
            Assert.That(TargetIndicatorGeometry.ShipBracketWidth(relation, true), Is.EqualTo(2));
    }

    [Test]
    public void EdgeTrianglesTrackOffScreenTargetsAndGrowInPlaceOnSelection()
    {
        var viewport = new Rect2(0, 0, 800, 600);
        var center = viewport.GetCenter();
        Span<Vector2> normal = stackalloc Vector2[3];
        Span<Vector2> selected = stackalloc Vector2[3];
        Vector2[] targets = [new(2000, 300), new(-1000, 300), new(400, -1000),
            new(400, 2000), new(2000, 2000), new(-2000, -2000)];
        foreach (var target in targets)
        {
            var label = target.ToString();
            TargetIndicatorGeometry.WriteTriangle(target, viewport, false, normal);
            TargetIndicatorGeometry.WriteTriangle(target, viewport, true, selected);
            Assert.That(selected[0], Is.EqualTo(normal[0]), label);
            Assert.That(selected[1].DistanceTo(selected[2]), Is.GreaterThan(normal[1].DistanceTo(normal[2])), label);
            var towardTarget = (target - center).Normalized();
            var towardTip = (selected[0] - center).Normalized();
            var direction = (selected[0] - (selected[1] + selected[2]) * .5f).Normalized();
            Assert.That(towardTip.Dot(towardTarget), Is.EqualTo(1).Within(.00001), label);
            Assert.That(direction.Dot(towardTarget), Is.EqualTo(1).Within(.00001), label);
            foreach (var point in selected) Assert.That(viewport.Grow(-8).HasPoint(point), Is.True, label);
        }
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
