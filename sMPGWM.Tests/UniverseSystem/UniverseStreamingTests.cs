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
    public void RejectedPositionDoesNotPublishPartialChunkHistory()
    {
        var chunks = new UniverseChunkCoordinator();
        var first = Vector2.Zero;
        var second = new Vector2(UniverseStreamingConfig.ChunkSize * 6, 0);
        var moved = new Vector2(UniverseStreamingConfig.ChunkSize * 12, 0);
        chunks.Update(new[] { first, second });

        Assert.Throws<ArgumentOutOfRangeException>(() => chunks.Update(new[] { moved, new Vector2(float.NaN, 0) }));
        Assert.That(chunks.ActiveChunks, Is.EquivalentTo(new[] { Vector2I.Zero, new Vector2I(6, 0) }));
        Assert.That(chunks.Update(new[] { moved, second }), Is.True);
        Assert.Multiple(() =>
        {
            Assert.That(chunks.ActiveChunks, Is.EquivalentTo(new[] { new Vector2I(12, 0), new Vector2I(6, 0) }));
            Assert.That(chunks.CachedChunks, Does.Not.Contain(Vector2I.Zero));
            Assert.That(chunks.ResidentChunks, Does.Contain(new Vector2I(12, 0)));
            Assert.That(chunks.Update(new[] { moved, second }), Is.False);
        });
    }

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
}
