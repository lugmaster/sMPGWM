using System.Buffers.Binary;
using Godot;
using sMPGWM.Scripts.MovementSystem;

namespace sMPGWM.Tests.MovementSystem;

public sealed class MovementConfigurationReplicationTests
{
    [Test]
    public void SnapshotWaitsForItsConfigurationAndNeverUsesAnOlderRevision()
    {
        var fixture = new MovementCodecFixture();
        var session = Guid.NewGuid();
        var sample = Sample();
        var samples = new[] { sample };
        var packet = new byte[MovementWire.SnapshotHeaderBytes + MovementWire.SampleBytes];
        MovementWire.SnapshotInto(session, 20, samples, fixture.Index, packet);
        var cache = new MovementConfigurationCache();
        var decoded = new List<MovementSample>();
        Assert.That(MovementWire.ReadSnapshot(packet, fixture.Resolve, cache, decoded, out _, out _), Is.False);
        cache.Remember(new(sample.Entity, sample.ConfigurationRevision - 1, sample.Configuration));
        Assert.That(MovementWire.ReadSnapshot(packet, fixture.Resolve, cache, decoded, out _, out _), Is.False);

        var configuration = new byte[MovementConfigurationWire.HeaderBytes + MovementConfigurationWire.StateBytes];
        MovementConfigurationWire.EncodeInto(session, samples, fixture.Index, configuration);
        var states = new MovementConfigurationState[1];
        Assert.That(MovementConfigurationWire.TryDecode(configuration, fixture.Resolve, states, out var identity, out var count), Is.True);
        Assert.That(identity, Is.EqualTo(session));
        Assert.That(count, Is.EqualTo(1));
        Assert.That(cache.Remember(states[0]), Is.True);
        Assert.That(MovementWire.ReadSnapshot(packet, fixture.Resolve, cache, decoded, out identity, out var tick), Is.True);
        Assert.That(identity, Is.EqualTo(session));
        Assert.That(tick, Is.EqualTo(20));
        Assert.That(decoded, Is.EqualTo(samples));
        Assert.That(packet.Length, Is.EqualTo(108));
    }

    [Test]
    public void BaselineSeedsANewClientWithoutDependingOnPreviouslyPublishedConfigurations()
    {
        var fixture = new MovementCodecFixture();
        var samples = new[] { Sample() };
        var session = Guid.NewGuid();
        var baseline = fixture.Snapshot(session, 20, samples);
        var decoded = new List<MovementSample>();
        Assert.That(MovementWire.ReadBaseline(baseline, fixture.Resolve, decoded, out _, out _), Is.True);
        var cache = new MovementConfigurationCache();
        foreach (var sample in decoded) cache.Remember(new(sample.Entity, sample.ConfigurationRevision, sample.Configuration));
        var snapshot = new byte[MovementWire.SnapshotHeaderBytes + MovementWire.SampleBytes];
        MovementWire.SnapshotInto(session, 22, samples, fixture.Index, snapshot);
        Assert.That(MovementWire.ReadSnapshot(snapshot, fixture.Resolve, cache, decoded, out _, out _), Is.True);
        Assert.That(decoded, Is.EqualTo(samples));
        Assert.That(baseline.Length - snapshot.Length, Is.EqualTo(25));
    }

    [Test]
    public void ConfigurationCacheRejectsConflictsAndDoesNotRollBackForReorderedSnapshots()
    {
        var cache = new MovementConfigurationCache();
        var sample = Sample();
        var state = new MovementConfigurationState(sample.Entity, sample.ConfigurationRevision, sample.Configuration);
        Assert.That(cache.Remember(state), Is.True);
        Assert.That(cache.Remember(state with { Revision = state.Revision - 1 }), Is.True);
        Assert.That(cache.TryResolve(state.Entity, state.Revision - 1, out _), Is.False);
        Assert.That(cache.Remember(state with { Configuration = state.Configuration with { Speed = 900 } }), Is.False);
        Assert.That(cache.TryResolve(state.Entity, state.Revision, out var current), Is.True);
        Assert.That(current, Is.EqualTo(state.Configuration));
        cache.Prune(_ => false);
        Assert.That(cache.TryResolve(state.Entity, state.Revision, out _), Is.False);
    }

    [Test]
    public void ConfigurationDecoderRejectsTruncationUnknownEntitiesAndInvalidState()
    {
        var fixture = new MovementCodecFixture();
        var samples = new[] { Sample() };
        var bytes = new byte[MovementConfigurationWire.HeaderBytes + MovementConfigurationWire.StateBytes];
        var destination = new MovementConfigurationState[1];
        MovementConfigurationWire.EncodeInto(Guid.NewGuid(), samples, fixture.Index, bytes);
        for (var length = 0; length < bytes.Length; length++)
            Assert.That(MovementConfigurationWire.TryDecode(bytes.AsSpan(0, length), fixture.Resolve, destination, out _, out _), Is.False);
        Assert.That(MovementConfigurationWire.TryDecode(bytes, _ => null, destination, out _, out _), Is.False);
        bytes[^1] = 4;
        Assert.That(MovementConfigurationWire.TryDecode(bytes, fixture.Resolve, destination, out _, out _), Is.False);
        bytes[^1] = 3;
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(MovementConfigurationWire.HeaderBytes + 4), -1);
        Assert.That(MovementConfigurationWire.TryDecode(bytes, fixture.Resolve, destination, out _, out _), Is.False);
    }

    [Test]
    public void CompactSnapshotsRemainAllocationFreeAfterPreparation()
    {
        var fixture = new MovementCodecFixture();
        var sample = Sample();
        var samples = new[] { sample };
        var session = Guid.NewGuid();
        var cache = new MovementConfigurationCache();
        cache.Remember(new(sample.Entity, sample.ConfigurationRevision, sample.Configuration));
        var bytes = new byte[MovementWire.SnapshotHeaderBytes + MovementWire.SampleBytes];
        var states = new List<MovementSample>(1);
        Func<string, int> index = fixture.Index;
        Func<int, string?> resolve = fixture.Resolve;
        var valid = true;
        for (var i = 0; i < 100; i++) RoundTrip();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) RoundTrip();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.That(valid, Is.True);
        Assert.That(allocated, Is.Zero);
        void RoundTrip()
        {
            MovementWire.SnapshotInto(session, 20, samples, index, bytes);
            valid &= MovementWire.ReadSnapshot(bytes, resolve, cache, states, out _, out _);
        }
    }

    private static MovementSample Sample() => new(1, Guid.NewGuid().ToString("N"), 1, 0,
        Vector2.Zero, 0, Vector2.One, default, 20, 0, 7,
        new(350, 600, 3, 2, 4, 9, true, true));
}
