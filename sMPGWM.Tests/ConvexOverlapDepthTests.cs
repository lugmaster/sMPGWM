using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class ConvexOverlapDepthTests
{
    private static Vector2[] Box(float left, float top, float right, float bottom) =>
        [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];

    [TestCase(10f, 0.0)]
    [TestCase(9.74f, 0.26)]
    [TestCase(9f, 1.0)]
    [TestCase(11f, 0.0)]
    public void ContactDepthDistinguishesTouchingShallowDeepAndDisjoint(float left, double expected)
    {
        var first = Box(0, 0, 10, 10);
        var second = Box(left, 2, left + 10, 8);
        Assert.That(ConvexOverlapDepth.Measure(first, second), Is.EqualTo(expected).Within(0.00001));
        Assert.That(ConvexOverlapDepth.Measure(second, first), Is.EqualTo(expected).Within(0.00001));
    }

    [Test]
    public void ContainmentMeasuresSeparationDistanceRatherThanIntersectionWidth()
    {
        var outer = Box(-5, -5, 5, 5);
        var inner = Box(-1, -1, 1, 1);
        Assert.That(ConvexOverlapDepth.Measure(outer, inner), Is.EqualTo(6).Within(0.00001));
        Assert.That(ConvexOverlapDepth.Measure(inner, outer), Is.EqualTo(6).Within(0.00001));
    }

    [Test]
    public void OffCenterContainmentUsesTheNearestExit()
    {
        Assert.That(ConvexOverlapDepth.Measure(Box(0, 0, 10, 10), Box(1, 4, 2, 6)), Is.EqualTo(2).Within(0.00001));
    }

    [TestCase(0.37f)]
    [TestCase(1.2f)]
    [TestCase(2.8f)]
    public void RotationPreservesPenetrationDepth(float rotation)
    {
        var first = Rotate(Box(0, 0, 10, 10), rotation);
        var second = Rotate(Box(9.74f, 2, 19.74f, 8), rotation);
        Assert.That(ConvexOverlapDepth.Measure(first, second), Is.EqualTo(0.26).Within(0.00001));
    }

    [Test]
    public void RotatedSeparatingAxisRejectsOverlappingBoundingBoxes()
    {
        var first = Rotate(Box(-3, -0.25f, 3, 0.25f), MathF.PI / 4);
        var second = Rotate(Box(-3, 0.35f, 3, 0.85f), MathF.PI / 4);
        Assert.That(ConvexOverlapDepth.Measure(first, second), Is.Zero);
        Assert.That(ConvexOverlapDepth.Measure(second, first), Is.Zero);
    }

    [Test]
    public void CornerContactHasNoPenetration()
    {
        Assert.That(ConvexOverlapDepth.Measure(Box(0, 0, 1, 1), Box(1, 1, 2, 2)), Is.Zero);
    }

    [Test]
    public void WindingDoesNotChangeDepth()
    {
        var first = Box(0, 0, 10, 10);
        var second = Box(9, 2, 19, 8);
        Array.Reverse(second);
        Assert.That(ConvexOverlapDepth.Measure(first, second), Is.EqualTo(1).Within(0.00001));
    }

    [Test]
    public void InvalidInputsFailInsteadOfReturningANonfiniteDepth()
    {
        var first = Box(0, 0, 10, 10);
        Assert.Throws<ArgumentException>(() => ConvexOverlapDepth.Measure(first, [new(0, 0), new(1, 1)]));
        Assert.Throws<ArgumentException>(() => ConvexOverlapDepth.Measure(first, [new(float.NaN, 0), new(1, 0), new(1, 1)]));
    }

    private static Vector2[] Rotate(Vector2[] points, float rotation)
    {
        var cosine = Math.Cos(rotation);
        var sine = Math.Sin(rotation);
        for (var i = 0; i < points.Length; i++)
            points[i] = new((float)(points[i].X * cosine - points[i].Y * sine), (float)(points[i].X * sine + points[i].Y * cosine));
        return points;
    }
}
