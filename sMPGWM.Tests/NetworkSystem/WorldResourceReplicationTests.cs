using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.NetworkSystem;

[Category("Godot")]
public sealed class WorldResourceReplicationTests
{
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
            var baseline = new WorldResourcePacket(1, true, 0, 1, rows, [], []);
            Assert.That(replication.Apply(baseline, world), Is.EqualTo(WorldResourceAdmission.Complete));
            var removal = new WorldResourcePacket(3, false, 0, 1, [], [rows[0].Id], []);
            Assert.That(replication.Apply(removal, world), Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(replication.Apply(baseline, world), Is.EqualTo(WorldResourceAdmission.Ignored));
            Assert.That(replication.Apply(new(2, false, 0, 1, rows, [], []), world), Is.EqualTo(WorldResourceAdmission.Ignored));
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
            Assert.That(replication.Apply(new(1, true, 0, 2, rows, [], []), world), Is.EqualTo(WorldResourceAdmission.Pending));
            Assert.That(replication.Apply(new(1, true, 1, 2, rows, [], []), world), Is.EqualTo(WorldResourceAdmission.Rejected));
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
