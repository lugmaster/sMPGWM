using Godot;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class CelestialStreamingDemandTests
{
    [Test]
    public void CachedChunksRequestDistantTexturesBeforeCameraCoverage()
    {
        var demand = new CelestialStreamingDemand([Body(0, new Vector2(30_000, 0), 100)], .6f);
        demand.Update(Vector2.Zero, View(Vector2.Zero));

        Assert.That(demand.Requested.ToArray(), Is.EqualTo(new[] { 0 }));
        Assert.That(demand.Priority(0), Is.EqualTo(CelestialStreamingDemand.ChunkCachePriority));
        Assert.That(demand.ResidentCount, Is.Zero);
    }

    [Test]
    public void ChunkPrefetchIncludesParallaxScaledRadiusAndMarginButRejectsCornerFalsePositive()
    {
        const float factor = .5f;
        const float edge = 3 * UniverseStreamingConfig.ChunkSize;
        const float radiusAndMargin = (1000 + 1024) / factor;
        var bodies = new[]
        {
            Body(0, new Vector2(edge + radiusAndMargin, 0), 1000),
            Body(1, new Vector2(edge + radiusAndMargin + 1, 0), 1000),
            Body(2, Vector2.One * (edge + radiusAndMargin * .8f), 1000)
        };
        var demand = new CelestialStreamingDemand(bodies, factor);
        demand.Update(Vector2.Zero, View(Vector2.Zero));

        Assert.That(demand.Wants(0), Is.True, "Tangency belongs to the cache footprint.");
        Assert.That(demand.Wants(1), Is.False);
        Assert.That(demand.Wants(2), Is.False, "A footprint bounding box is only the broad phase.");
    }

    [Test]
    public void CameraRequestsPromoteAndDowngradeWithoutDuplicatingChunkCandidates()
    {
        var position = new Vector2(10_000, 0);
        var demand = new CelestialStreamingDemand([Body(0, position, 100)], .6f);
        demand.Update(position, View(position * .6f));
        Assert.That(demand.Requested.Length, Is.EqualTo(1));
        Assert.That(demand.Priority(0), Is.EqualTo(CelestialStreamingDemand.ResidentPriority));

        demand.Update(Vector2.Zero, View(Vector2.Zero));
        Assert.That(demand.Requested.Length, Is.EqualTo(1));
        Assert.That(demand.Priority(0), Is.EqualTo(CelestialStreamingDemand.ChunkCachePriority));
    }

    [Test]
    public void WideCameraCanRequestCelestialsOutsideCachedChunks()
    {
        var demand = new CelestialStreamingDemand([Body(0, new Vector2(1_000_000, 0), 100)], .6f);
        demand.Update(Vector2.Zero, new Rect2(-700_000, -100, 1_400_000, 200));
        Assert.That(demand.Priority(0), Is.EqualTo(CelestialStreamingDemand.ResidentPriority));
    }

    [Test]
    public void TeleportRemovesOldChunkRequestsAndRequestsNewLocation()
    {
        var far = new Vector2(1_000_000, 0);
        var demand = new CelestialStreamingDemand([Body(0, Vector2.Zero, 100), Body(1, far, 100)], .6f);
        demand.Update(Vector2.Zero, View(Vector2.Zero));
        Assert.That(demand.Wants(0), Is.True);
        Assert.That(demand.Wants(1), Is.False);

        demand.Update(far, View(far * .6f));
        Assert.That(demand.Wants(0), Is.False);
        Assert.That(demand.Wants(1), Is.True);
    }

    [Test]
    public void CameraMotionWithinCachedChunksDoesNotAllocate()
    {
        var demand = new CelestialStreamingDemand([Body(0, new Vector2(10_000, 0), 100)], .6f);
        for (var i = 0; i < 100; i++)
        {
            var position = new Vector2(i + 1, 0);
            demand.Update(position, View(position * .6f));
        }
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++)
        {
            var position = new Vector2(i + 1, 0);
            demand.Update(position, View(position * .6f));
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(allocated, Is.Zero);
    }

    [TestCase(.01f)]
    [TestCase(.6f)]
    [TestCase(1f)]
    public void SharedFootprintUsesWorldCoordinatesAndIncludesTangency(float factor)
    {
        var body = Body(0, new Vector2(30_000, 50_000), 600);
        var radius = 600 / factor;
        Assert.That(CelestialFootprint.Radius(body, factor), Is.EqualTo(radius));
        Assert.That(CelestialFootprint.Bounds(body, factor).GetCenter(), Is.EqualTo(body.Position));
        Assert.That(CelestialFootprint.Intersects(body, factor,
            new Rect2(body.Position + new Vector2(radius, 0), Vector2.One)), Is.True);
        Assert.That(CelestialFootprint.Intersects(body, factor,
            new Rect2(body.Position + new Vector2(radius + 2, 0), Vector2.One)), Is.False);
        Assert.That(body.Radius, Is.EqualTo(600));
    }

    private static Rect2 View(Vector2 center) => new(center - Vector2.One * 100, Vector2.One * 200);
    private static UniverseBody Body(int id, Vector2 position, float radius)
        => new(id, -1, 0, UniverseBodyRole.Planet, position, radius, 0, 1, 0, 0, Vector2.Zero, false);
}
