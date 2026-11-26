using Godot;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests.UniverseSystem;

public sealed class UniverseStreamingTests
{
    [Test]
    public void LocalNeighborhoodHasNineResidentAndSixteenAdditionalCachedChunks()
    {
        var chunks = new UniverseChunkCoordinator();
        chunks.Update(new[] { new Vector2(200, 100) });
        Assert.Multiple(() =>
        {
            Assert.That(chunks.ActiveChunks.Count, Is.EqualTo(1));
            Assert.That(chunks.ResidentChunks.Count, Is.EqualTo(9));
            Assert.That(chunks.CachedChunks.Count, Is.EqualTo(25));
            Assert.That(chunks.CachedChunks, Does.Contain(new Vector2I(-2, -2)));
            Assert.That(chunks.ResidentChunks, Does.Not.Contain(new Vector2I(-2, -2)));
        });
    }

    [Test]
    public void TenSeparatedPlayersRetainAllTheirNeighborhoodsAndDisconnectReleasesCoverage()
    {
        var positions = new Vector2[10];
        for (var i = 0; i < positions.Length; i++) positions[i] = new Vector2(i * UniverseStreamingConfig.ChunkSize * 6, 0);
        var chunks = new UniverseChunkCoordinator();
        chunks.Update(positions);
        Assert.Multiple(() =>
        {
            Assert.That(chunks.ActiveChunks.Count, Is.EqualTo(10));
            Assert.That(chunks.ResidentChunks.Count, Is.EqualTo(90));
            Assert.That(chunks.CachedChunks.Count, Is.EqualTo(250));
        });
        chunks.Update(positions.AsSpan(0, 1));
        Assert.That(chunks.CachedChunks.Count, Is.EqualTo(25));
        chunks.Update(ReadOnlySpan<Vector2>.Empty);
        Assert.That(chunks.CachedChunks, Is.Empty);
    }

    [Test]
    public void NearbyPlayersShareCoverageWithoutDuplicates()
    {
        var chunks = new UniverseChunkCoordinator();
        chunks.Update(new[] { Vector2.Zero, new Vector2(UniverseStreamingConfig.ChunkSize, 0) });
        Assert.Multiple(() =>
        {
            Assert.That(chunks.ResidentChunks.Count, Is.EqualTo(12));
            Assert.That(chunks.CachedChunks.Count, Is.EqualTo(30));
        });
    }

    [TestCase(-0.5f, -1)]
    [TestCase(-16384f, -1)]
    [TestCase(-16384.5f, -2)]
    [TestCase(16384f, 1)]
    public void NegativeCoordinatesUseFloor(float x, int expected)
        => Assert.That(UniverseChunkCoordinator.ChunkAt(new Vector2(x, 0)).X, Is.EqualTo(expected));

    [Test]
    public void MovingInsideOneChunkDoesNotRebuildCoverageOrAllocate()
    {
        var chunks = new UniverseChunkCoordinator();
        Span<Vector2> positions = stackalloc Vector2[1];
        chunks.Update(positions);
        for (var i = 0; i < 100; i++) chunks.Update(positions);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var changed = false;
        for (var i = 0; i < 100; i++)
        {
            positions[0] = new Vector2(i * 20, i);
            changed |= chunks.Update(positions);
        }
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Multiple(() =>
        {
            Assert.That(changed, Is.False);
            Assert.That(bytes, Is.Zero);
        });
    }

    [Test]
    public void ProjectionIsSlowNearTheAnchorMonotonicAndBoundedAtDistance()
    {
        var near = CelestialProjection.RelativePosition(new Vector2(0.1f, 0), Vector2.Zero);
        Assert.That(near.X / 0.1f, Is.EqualTo(UniverseStreamingConfig.NearParallax).Within(0.0001));
        var previous = 0f;
        for (var distance = 100; distance <= 500_000; distance += 100)
        {
            var projected = CelestialProjection.RelativePosition(new Vector2(distance, 0), Vector2.Zero);
            Assert.That(projected.X, Is.GreaterThan(previous));
            Assert.That(distance - projected.X, Is.LessThanOrEqualTo(CelestialProjection.MaximumDisplacement + 0.04f));
            previous = projected.X;
        }
    }

    [Test]
    public void ProjectionHasNoJumpAtChunkBoundaryAndPreservesBodyAnchor()
    {
        var body = new Vector2(20000, 10000);
        var before = CelestialProjection.RelativePosition(body, new Vector2(16383.5f, 0));
        var after = CelestialProjection.RelativePosition(body, new Vector2(16384.5f, 0));
        Assert.Multiple(() =>
        {
            Assert.That(before.DistanceTo(after), Is.LessThanOrEqualTo(1.001f));
            Assert.That(CelestialProjection.RelativePosition(body, body), Is.EqualTo(Vector2.Zero));
        });
    }

    [Test]
    public void SharedPlanetAnchorPreservesMoonSeparationDuringFlight()
    {
        var planet = new Vector2(50000, 10000);
        var moon = planet + new Vector2(1600, -400);
        for (var x = 45000; x < 55000; x += 100)
        {
            var camera = new Vector2(x, 10000);
            var planetScreen = CelestialProjection.RelativePosition(planet, camera);
            var moonScreen = CelestialProjection.RelativePosition(moon, planet, camera);
            Assert.That((moonScreen - planetScreen).DistanceTo(moon - planet), Is.LessThan(0.001f));
        }
    }

    [Test]
    public void SpatialQueriesIncludeOverlappingBoundsOnceAndCoverParallaxDisplacement()
    {
        var body = new UniverseBody(0, -1, 0, UniverseBodyRole.Sun, new Vector2(16390, 0), 4096, 2048, 0, 1, 0, 0, Vector2.Zero, true);
        var index = new UniverseSpatialIndex(new[] { body });
        Span<int> result = stackalloc int[1];
        Assert.That(index.QueryNeighborhood(Vector2I.Zero, 0, result), Is.EqualTo(1));
        Assert.That(index.QueryNeighborhood(Vector2I.Zero, 2, result), Is.EqualTo(1));
        Assert.That(result[0], Is.Zero);
        Assert.That(index.QueryNeighborhood(new Vector2I(20, 20), 2, result), Is.Zero);
    }
}
