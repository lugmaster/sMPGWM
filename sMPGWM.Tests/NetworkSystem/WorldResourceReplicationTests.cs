using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class WorldResourceReplicationTests
{
    private static WorldResourcePacket ReadChunk(WorldResourceReplication publisher, int index = 0)
    {
        using var wire = publisher.EncodeChunk("session", index);
        Assert.That(WorldResourceCodec.TryDecode(wire, "session", out var packet), Is.True);
        return packet;
    }

    [Test]
    public void DriftAndPartialPickupConvergeForExistingAndJoiningPlayers()
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        using var joining = new TestWorldContext(authoritative: false);
        var world = host.GameWorld;
        var replica = client.GameWorld;
        var publisher = new WorldResourceReplication();
        var receiver = new WorldResourceReplication();
        var late = new WorldResourceReplication();
        world.Loot.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Right);
        world.Loot.Spawn("iron_ore", 5, Vector2.One, Vector2.Up);
        var first = world.Loot.Drops[0];
        var other = world.Loot.Drops[1];
        Assert.That(publisher.PrepareChanges(world), Is.True);
        publisher.PrepareBaseline(world);
        Assert.That(receiver.Apply(ReadChunk(publisher), replica), Is.EqualTo(WorldResourceAdmission.Complete));
        var unaffected = replica.Loot.Drops[1];
        var item = replica.ItemStore.GetItem(unaffected.ItemId);

        world.Loot.Advance(0.1);
        Assert.That(publisher.PrepareChanges(world), Is.True);
        var drift = ReadChunk(publisher);
        Assert.That(drift.Loot, Is.Empty);
        Assert.That(drift.Motion, Has.Length.EqualTo(2));
        Assert.That(receiver.Apply(drift, replica), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(unaffected.Position, Is.EqualTo(other.Position));
        Assert.That(unaffected.Drift, Is.EqualTo(other.Drift));

        var inventory = world.ItemStore.CreateContainer(1);
        world.ItemStore.CreateItems(inventory, "iron_ore", 23);
        Assert.That(world.Loot.Collect(first.Id, inventory), Is.EqualTo(2));
        world.Loot.Advance(0.1);
        publisher.PrepareBaseline(world);
        var baseline = ReadChunk(publisher);
        Assert.That(baseline.Motion, Is.Empty);
        Assert.That(late.Apply(baseline, joining.GameWorld), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(late.Apply(drift, joining.GameWorld), Is.EqualTo(WorldResourceAdmission.Ignored));
        var revision = joining.GameWorld.Loot.Revision;
        Assert.That(publisher.PrepareChanges(world), Is.True);
        var pickup = ReadChunk(publisher);
        Assert.That(pickup.Loot, Has.Length.EqualTo(1));
        Assert.That(pickup.Motion, Has.Length.EqualTo(1));
        Assert.That(receiver.Apply(pickup, replica), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(late.Apply(pickup, joining.GameWorld), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(joining.GameWorld.Loot.Revision, Is.EqualTo(revision));
        Assert.That(replica.ItemStore.GetItem(first.ItemId).Count, Is.EqualTo(8));
        Assert.That(joining.GameWorld.ItemStore.GetItem(first.ItemId).Count, Is.EqualTo(8));

        Assert.That(world.Loot.Collect(first.Id, world.ItemStore.CreateContainer(1)), Is.EqualTo(8));
        world.Loot.Advance(10);
        Assert.That(publisher.PrepareChanges(world), Is.True);
        var removal = ReadChunk(publisher);
        Assert.That(removal.Removed, Is.EqualTo(new[] { first.Id }));
        Assert.That(receiver.Apply(removal, replica), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(late.Apply(removal, joining.GameWorld), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(replica.Loot.Drops, Has.Count.EqualTo(1));
        Assert.That(replica.Loot.Drops[0], Is.SameAs(unaffected));
        Assert.That(replica.ItemStore.GetItem(unaffected.ItemId), Is.SameAs(item));
        Assert.That(unaffected.Drift, Is.EqualTo(Vector2.Zero));
        Assert.That(joining.GameWorld.Loot.Drops[0].Position, Is.EqualTo(other.Position));
        Assert.That(publisher.PrepareChanges(world), Is.False);
    }

    [Test]
    public void MotionWaitsForEveryChunkAndRejectsConflictingUpdatesBeforeApplyingAny()
    {
        using var host = new TestWorldContext();
        using var client = new TestWorldContext(authoritative: false);
        var world = host.GameWorld;
        var replica = client.GameWorld;
        var publisher = new WorldResourceReplication();
        var receiver = new WorldResourceReplication();
        for (var i = 0; i <= WorldResourceCodec.RowsPerChunk; i++)
            world.Loot.Spawn("iron_ore", 1, Vector2.Zero, Vector2.Up);
        publisher.PrepareChanges(world);
        publisher.PrepareBaseline(world);
        Assert.That(receiver.Apply(ReadChunk(publisher), replica), Is.EqualTo(WorldResourceAdmission.Pending));
        Assert.That(receiver.Apply(ReadChunk(publisher, 1), replica), Is.EqualTo(WorldResourceAdmission.Complete));
        world.Loot.Advance(0.1);
        Assert.That(publisher.PrepareChanges(world), Is.True);
        Assert.That(publisher.ChunkCount, Is.EqualTo(2));
        var first = ReadChunk(publisher);
        var last = ReadChunk(publisher, 1);
        Assert.That(last.Motion, Has.Length.EqualTo(1));
        Assert.That(new WorldResourceReplication().Apply(first with { Chunks = 1 }, replica), Is.EqualTo(WorldResourceAdmission.Rejected));
        Assert.That(receiver.Apply(first, replica), Is.EqualTo(WorldResourceAdmission.Pending));
        Assert.That(replica.Loot.Drops[0].Position, Is.EqualTo(Vector2.Zero));
        Assert.That(receiver.Apply(last, replica), Is.EqualTo(WorldResourceAdmission.Complete));
        Assert.That(replica.Loot.Drops[^1].Position, Is.EqualTo(world.Loot.Drops[^1].Position));

        var current = first.Motion[0];
        var next = current with { Position = Vector2.One, Revision = current.Revision + 1 };
        var batch = first.Batch + 1;
        var delta = new WorldResourcePacket(batch, false, 0, 1, [], [], [], [next]);
        var previous = replica.Loot.Revision;
        Assert.That(receiver.Apply(delta with { Removed = [next.Id] }, replica), Is.EqualTo(WorldResourceAdmission.Rejected));
        var bad = last.Motion[0] with { ContainerRevision = 42, Revision = next.Revision };
        Assert.That(receiver.Apply(delta with { Batch = ++batch, Motion = [next, bad] }, replica), Is.EqualTo(WorldResourceAdmission.Rejected));
        Assert.That(receiver.Apply(delta with { Batch = ++batch, Motion = [next with { Id = long.MaxValue - 1 }] }, replica),
            Is.EqualTo(WorldResourceAdmission.Rejected));
        Assert.That(replica.Loot.Revision, Is.EqualTo(previous));
        Assert.That(replica.Loot.Drops[0].Position, Is.EqualTo(current.Position));
    }

    [Test]
    public void RemovedLootCannotReturnThroughAnOlderOrDuplicateBatch()
    {
        var world = new GameWorld();
        using var source = new WorldLootStore(new ItemStore());
        var replication = new WorldResourceReplication();
        try
        {
            source.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Zero);
            var rows = source.Capture();
            var baseline = new WorldResourcePacket(1, true, 0, 1, rows, [], [], []);
            Assert.That(replication.Apply(baseline, world), Is.EqualTo(WorldResourceAdmission.Complete));
            var removal = new WorldResourcePacket(3, false, 0, 1, [], [rows[0].Id], [], []);
            Assert.That(replication.Apply(removal, world), Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(replication.Apply(baseline, world), Is.EqualTo(WorldResourceAdmission.Ignored));
            Assert.That(replication.Apply(new(2, false, 0, 1, rows, [], [], []), world), Is.EqualTo(WorldResourceAdmission.Ignored));
            Assert.That(replication.Apply(removal, world), Is.EqualTo(WorldResourceAdmission.Ignored));
            Assert.That(world.Loot.Drops, Is.Empty);
            replication.Reset();
            Assert.That(replication.HasBaseline, Is.False);
            Assert.That(replication.Apply(baseline, world), Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(world.Loot.Drops.Count, Is.EqualTo(1));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void DuplicateIdentityAcrossChunksIsRejectedBeforeLootChanges()
    {
        var world = new GameWorld();
        using var source = new WorldLootStore(new ItemStore());
        var replication = new WorldResourceReplication();
        try
        {
            source.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Zero);
            var rows = source.Capture();
            Assert.That(replication.Apply(new(1, true, 0, 2, rows, [], [], []), world), Is.EqualTo(WorldResourceAdmission.Pending));
            Assert.That(replication.Apply(new(1, true, 1, 2, rows, [], [], []), world), Is.EqualTo(WorldResourceAdmission.Rejected));
            Assert.That(world.Loot.Drops, Is.Empty);
            Assert.That(replication.HasBaseline, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void BaselinePreparationDoesNotHideChangesFromExistingPeers()
    {
        var world = new GameWorld();
        var replication = new WorldResourceReplication();
        try
        {
            Assert.That(replication.PrepareChanges(world), Is.False);
            world.Loot.Spawn("iron_ore", 10, Vector2.Zero, Vector2.Zero);
            replication.PrepareBaseline(world);
            using var baseline = replication.EncodeChunk("session", 0);
            Assert.That(WorldResourceCodec.TryDecode(baseline, "session", out var initial), Is.True);
            Assert.That(initial.Baseline, Is.True);
            Assert.That(replication.PrepareChanges(world), Is.True);
            using var delta = replication.EncodeChunk("session", 0);
            Assert.That(WorldResourceCodec.TryDecode(delta, "session", out var change), Is.True);
            Assert.That(change.Baseline, Is.False);
            Assert.That(change.Batch, Is.GreaterThan(initial.Batch));
            Assert.That(change.Loot[0].Id, Is.EqualTo(initial.Loot[0].Id));
            Assert.That(replication.PrepareChanges(world), Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }
}
