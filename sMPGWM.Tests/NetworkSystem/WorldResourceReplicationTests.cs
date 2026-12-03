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
            var baseline = new WorldResourcePacket(1, true, 0, 1, [], rows, [], []);
            Assert.That(replication.Apply(baseline, world), Is.EqualTo(WorldResourceAdmission.Complete));
            var removal = new WorldResourcePacket(3, false, 0, 1, [], [], [rows[0].Id], []);
            Assert.That(replication.Apply(removal, world), Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(replication.Apply(baseline, world), Is.EqualTo(WorldResourceAdmission.Ignored));
            Assert.That(replication.Apply(new(2, false, 0, 1, [], rows, [], []), world), Is.EqualTo(WorldResourceAdmission.Ignored));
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
            Assert.That(replication.Apply(new(1, true, 0, 2, [], rows, [], []), world), Is.EqualTo(WorldResourceAdmission.Pending));
            Assert.That(replication.Apply(new(1, true, 1, 2, [], rows, [], []), world), Is.EqualTo(WorldResourceAdmission.Rejected));
            Assert.That(world.Loot.Drops, Is.Empty);
            Assert.That(replication.HasBaseline, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void MiningDeltasReceivedBeforeInstallationAreMergedAndThenUseTheInstalledState()
    {
        var world = new GameWorld();
        var replication = new WorldResourceReplication();
        var initial = new AsteroidMiningSnapshot(17, 100, 100, 0, 0, 0, true, 1, 1, -1);
        var depleted = initial with { CurrentHardness = 0, ProcessedThreshold = 10, Active = false, Revision = 2, RespawnTick = 1000 };
        try
        {
            Assert.That(replication.Apply(new(1, true, 0, 1, [initial, initial with { Id = 18 }], [], [], []), world), Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(replication.Apply(new(2, false, 0, 1, [depleted], [], [], []), world), Is.EqualTo(WorldResourceAdmission.Complete));
            var assets = AsteroidPreparation.Current!;
            var preset = assets.Definitions.Fields[0];
            var plain = -1;
            var resource = -1;
            foreach (var appearance in assets.Definitions.Appearances)
            {
                if (appearance.AtlasId != preset.AtlasId || appearance.ArchetypeId != preset.ArchetypeId) continue;
                if (appearance.TypeId == "plain" && plain < 0) plain = appearance.CatalogueIndex;
                else if (appearance.TypeId != "plain" && resource < 0) resource = appearance.CatalogueIndex;
            }
            Assert.That(plain, Is.GreaterThanOrEqualTo(0));
            Assert.That(resource, Is.GreaterThanOrEqualTo(0));
            world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 19,
                [new AsteroidFieldRecord(1, 0, Vector2.Zero, 2)],
                [new AsteroidInstanceRecord(17, 1, plain, new(-150, 0), 0),
                    new AsteroidInstanceRecord(18, 1, resource, new(150, 0), 0)]));
            Assert.That(world.AsteroidMiningStates[17].Snapshot, Is.EqualTo(depleted));
            var respawned = initial with { Generation = 2, Revision = 3 };
            Assert.That(replication.Apply(new(3, false, 0, 1, [respawned], [], [], []), world), Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(world.AsteroidMiningStates[17].Snapshot, Is.EqualTo(respawned));
            Assert.That(replication.Apply(new(4, false, 0, 1, [depleted], [], [], []), world), Is.EqualTo(WorldResourceAdmission.Complete));
            Assert.That(world.AsteroidMiningStates[17].Snapshot, Is.EqualTo(respawned));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void WarmMiningBatchApplicationDoesNotAllocateCollectionCopies()
    {
        var world = new GameWorld();
        var replication = new WorldResourceReplication();
        var initial = new AsteroidMiningSnapshot(17, 100, 100, 0, 0, 0, true, 1, 1, -1);
        try
        {
            Assert.That(replication.Apply(new(1, true, 0, 1, [initial, initial with { Id = 18 }], [], [], []), world), Is.EqualTo(WorldResourceAdmission.Complete));
            var assets = AsteroidPreparation.Current!;
            var preset = assets.Definitions.Fields[0];
            var plain = -1;
            var resource = -1;
            foreach (var appearance in assets.Definitions.Appearances)
            {
                if (appearance.AtlasId != preset.AtlasId || appearance.ArchetypeId != preset.ArchetypeId) continue;
                if (appearance.TypeId == "plain" && plain < 0) plain = appearance.CatalogueIndex;
                else if (appearance.TypeId != "plain" && resource < 0) resource = appearance.CatalogueIndex;
            }
            world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 19,
                [new AsteroidFieldRecord(1, 0, Vector2.Zero, 2)],
                [new AsteroidInstanceRecord(17, 1, plain, new(-150, 0), 0),
                    new AsteroidInstanceRecord(18, 1, resource, new(150, 0), 0)]));
            var packets = new WorldResourcePacket[256];
            for (var i = 0; i < packets.Length; i++)
                packets[i] = new(i + 2, false, 0, 1, [initial with { Revision = i + 2 }], [], [], []);
            for (var i = 0; i < 128; i++) replication.Apply(packets[i], world);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var completed = 0;
            for (var i = 128; i < packets.Length; i++)
                if (replication.Apply(packets[i], world) == WorldResourceAdmission.Complete) completed++;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(completed, Is.EqualTo(128));
            Assert.That(allocated, Is.Zero);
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
