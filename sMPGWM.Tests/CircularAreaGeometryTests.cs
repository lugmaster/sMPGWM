using Godot;
using sMPGWM.Scripts.AbilitySystem;

namespace sMPGWM.Tests;

public sealed class CircularAreaGeometryTests
{
    private static Vector2[] Hull(Vector2 position, float rotation = 0)
    {
        Vector2[] points = [new(-2, -1), new(3, -1), new(1, 2), new(-2, 1)];
        var transform = new Transform2D(rotation, position);
        for (var i = 0; i < points.Length; i++) points[i] = transform * points[i];
        return points;
    }

    [Test]
    public void HullContactPrecedesCentreEntryAndTangencyIsIncluded()
    {
        var tangent = Hull(new Vector2(12, 0));
        Assert.That(CircularAreaGeometry.Overlaps(Vector2.Zero, 10, tangent), Is.True);
        Assert.That(CircularAreaGeometry.LinearIntensity(Vector2.Zero, 10, new Vector2(12, 0), tangent), Is.Zero.Within(1e-8));
        Assert.That(CircularAreaGeometry.Overlaps(Vector2.Zero, 10, Hull(new Vector2(12.01f, 0))), Is.False);
        var entering = Hull(new Vector2(11, 0));
        Assert.That(CircularAreaGeometry.LinearIntensity(Vector2.Zero, 10, new Vector2(11, 0), entering), Is.EqualTo(1d / 12).Within(1e-8));
    }

    [Test]
    public void ContainmentAndCentreProduceFullIntensity()
    {
        var hull = Hull(Vector2.Zero);
        Assert.That(CircularAreaGeometry.Overlaps(Vector2.Zero, .1f, hull), Is.True);
        Assert.That(CircularAreaGeometry.LinearIntensity(Vector2.Zero, 10, Vector2.Zero, hull), Is.EqualTo(1));
        Assert.That(CircularAreaGeometry.LinearIntensity(Vector2.Zero, 10, new Vector2(1, 0), Hull(new Vector2(1, 0))), Is.LessThan(1));
    }

    [TestCase(0.3f, 0.7f)]
    [TestCase(1.7f, 2.8f)]
    [TestCase(-2.2f, -0.5f)]
    public void RotatedAsymmetricHullFalloffIsLinearAlongItsRadialPath(float rotation, float angle)
    {
        var direction = Vector2.FromAngle(angle);
        var position = direction * 5;
        var intensity = CircularAreaGeometry.LinearIntensity(Vector2.Zero, 10, position, Hull(position, rotation));
        var contact = 5 / (1 - intensity);
        var outside = direction * (float)(contact + .01);
        var inside = direction * (float)(contact - .01);
        Assert.That(CircularAreaGeometry.Overlaps(Vector2.Zero, 10, Hull(outside, rotation)), Is.False);
        Assert.That(CircularAreaGeometry.Overlaps(Vector2.Zero, 10, Hull(inside, rotation)), Is.True);
        foreach (var fraction in new[] { .1f, .3f, .7f, .9f })
        {
            var sample = direction * (float)(contact * fraction);
            Assert.That(CircularAreaGeometry.LinearIntensity(Vector2.Zero, 10, sample, Hull(sample, rotation)),
                Is.EqualTo(1 - fraction).Within(1e-6));
        }
    }

    [Test]
    public void GeometryQueriesAllocateNoManagedMemory()
    {
        var position = new Vector2(8, 2);
        var hull = Hull(position, .7f);
        for (var i = 0; i < 128; i++)
        {
            CircularAreaGeometry.Overlaps(Vector2.Zero, 10, hull);
            CircularAreaGeometry.LinearIntensity(Vector2.Zero, 10, position, hull);
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 256; i++)
        {
            CircularAreaGeometry.Overlaps(Vector2.Zero, 10, hull);
            CircularAreaGeometry.LinearIntensity(Vector2.Zero, 10, position, hull);
        }
        Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
    }
}
