using Godot;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Tests;

public sealed class ConvexOverlapDepthTests
{
    private static Vector2[] Box(float left, float top, float right, float bottom) =>
        [new(left, top), new(right, top), new(right, bottom), new(left, bottom)];

    [Test]
    public void ContactDepthIsSymmetricAndInvariantUnderRotationAndWinding()
    {
        var box = Box(0, 0, 10, 10);
        var overlapping = Box(9.74f, 2, 19.74f, 8);
        Assert.That(ConvexOverlapDepth.Measure(box, Box(11, 2, 21, 8)), Is.Zero, "Separated");
        Assert.That(ConvexOverlapDepth.Measure(box, Box(10, 2, 20, 8)), Is.Zero, "Edge contact");
        Assert.That(ConvexOverlapDepth.Measure(box, Box(10, 10, 20, 20)), Is.Zero, "Corner contact");
        Assert.That(ConvexOverlapDepth.Measure(box, overlapping), Is.EqualTo(.26).Within(.00001));
        Array.Reverse(overlapping);
        Assert.That(ConvexOverlapDepth.Measure(overlapping, box), Is.EqualTo(.26).Within(.00001));
        Assert.That(ConvexOverlapDepth.Measure(Rotate(box, 1.2f), Rotate(overlapping, 1.2f)), Is.EqualTo(.26).Within(.00001));
    }

    [Test]
    public void ContainmentMeasuresDistanceToTheNearestExit()
    {
        var outer = Box(0, 0, 10, 10);
        var inner = Box(4, 4, 6, 6);
        Assert.That(ConvexOverlapDepth.Measure(outer, inner), Is.EqualTo(6).Within(.00001));
        Assert.That(ConvexOverlapDepth.Measure(inner, outer), Is.EqualTo(6).Within(.00001));
        Assert.That(ConvexOverlapDepth.Measure(outer, Box(1, 4, 2, 6)), Is.EqualTo(2).Within(.00001));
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
