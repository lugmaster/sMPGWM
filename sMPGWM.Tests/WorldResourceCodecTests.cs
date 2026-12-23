using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class WorldResourceCodecTests
{
    [Test]
    public void MotionRejectsBaselinesIncompleteRowsInvalidIdsAndNonfiniteVectors()
    {
        var update = new WorldLootMotion(1, 7, 2, Vector2.One, Vector2.Right);
        using var packet = WorldResourceCodec.Encode("session", 1, false, 0, 1, [], [], [], [update]);
        AssertScalars(packet);
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out var decoded), Is.True);
        Assert.That(decoded.Motion, Is.EqualTo(new[] { update }));
        packet[3] = true;
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False);
        packet[3] = false;
        using var rows = packet[9].AsGodotArray();
        for (var field = 0; field < rows.Count; field++)
        {
            var value = rows[field];
            if (field < 3) rows[field] = 0;
            else rows[field] = field % 2 == 0 ? double.NaN : double.MaxValue;
            Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False, $"Motion field {field}");
            rows[field] = value;
        }
        rows.Add(1);
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False);
    }

    [TestCase(5)]
    [TestCase(10)]
    public void DriftUsesFewerBytesAndAllocationsThanFullStacks(int players)
    {
        using var loot = new WorldLootStore(new ItemStore());
        var motion = new WorldLootMotion[WorldResourceCodec.RowsPerChunk];
        for (var i = 0; i < motion.Length; i++)
            loot.Spawn("iron_ore", 5, Vector2.One * i, Vector2.Right * 18);
        loot.Advance(1d / 30);
        var stacks = loot.Capture();
        for (var i = 0; i < motion.Length; i++)
        {
            var drop = stacks[i];
            motion[i] = new(drop.Id, drop.Revision, drop.Items.Revision, drop.Position, drop.Drift);
        }

        var full = Measure(stacks, []);
        var drift = Measure([], motion);
        TestContext.Out.WriteLine($"{players} players, {motion.Length} moving drops. Serialized bytes {full.Bytes} to {drift.Bytes}, " +
            $"managed bytes {full.Managed} to {drift.Managed} per tick.");
        Assert.That(drift.Bytes, Is.LessThan(full.Bytes));
        Assert.That(drift.Managed, Is.LessThan(full.Managed / 2));

        (int Bytes, long Managed) Measure(WorldLootSnapshot[] items, WorldLootMotion[] updates)
        {
            var recipients = players - 1;
            using var warmup = WorldResourceCodec.Encode("session", 1, false, 0, 1, items, [], [], updates);
            Assert.That(WorldResourceCodec.TryDecode(warmup, "session", out _), Is.True);
            var bytes = GD.VarToBytes(warmup).Length * recipients;
            var valid = true;
            var before = GC.GetAllocatedBytesForCurrentThread();
            const int ticks = 8;
            for (var tick = 1; tick <= ticks; tick++)
            {
                using var wire = WorldResourceCodec.Encode("session", tick, false, 0, 1, items, [], [], updates);
                for (var peer = 0; peer < recipients; peer++)
                    valid &= WorldResourceCodec.TryDecode(wire, "session", out _);
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(valid, Is.True);
            return (bytes, allocated / ticks);
        }
    }

    [Test]
    public void StationRowsRoundTripPermanentDestructionAndRecoveryClock()
    {
        var station = new SpaceStationSnapshot(12, 0, 8, new Vector2(1200, -42), 0, 0, 12.25, 6, 21.5, false, true, 44);
        using var packet = WorldResourceCodec.Encode("session", 1, true, 0, 1, [], [], [station], []);
        AssertScalars(packet);
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out var decoded), Is.True);
        Assert.That(decoded.Stations, Is.EqualTo(new[] { station }));
    }

    [Test]
    public void StationRecoveryProgressCannotFallBelowTheRemainingShield()
    {
        var station = new SpaceStationSnapshot(12, 0, 8, Vector2.Zero, 1200, 10, 15, 0, 21.5, true, false, 44)
            { ShieldRecoveryRestored = 21.25 };
        using var packet = WorldResourceCodec.Encode("session", 1, false, 0, 1, [], [], [station], []);
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out var decoded), Is.True);
        Assert.That(decoded.Stations[0], Is.EqualTo(station));
        using var rows = packet[8].AsGodotArray();
        using var row = rows[0].AsGodotArray();
        foreach (var invalid in new[] { -2, 9.5, double.NaN, double.PositiveInfinity })
        {
            row[13] = invalid;
            Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False);
        }
    }

    [Test]
    public void StationUpdatesRejectNegativeFieldsAndMissingRevision()
    {
        var station = new SpaceStationSnapshot(12, 0, 8, Vector2.Zero, 1200, 0, 15, 6, 21.5, false, false, 44);
        using var packet = WorldResourceCodec.Encode("session", 1, true, 0, 1, [], [], [station], []);
        using var rows = packet[8].AsGodotArray();
        using var row = rows[0].AsGodotArray();
        foreach (var index in new[] { 0, 1, 2, 5, 6, 7, 8, 9, 12 })
        {
            var original = row[index];
            row[index] = index == 12 ? 0 : -1;
            Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False, $"Station field {index}");
            row[index] = original;
        }
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.True);
    }

    [Test]
    public void StationChunkingIncludesLastRowAndRejectsActiveTombstone()
    {
        var stations = new SpaceStationSnapshot[33];
        for (var i = 0; i < stations.Length; i++)
            stations[i] = new(i + 1, 0, i, Vector2.Zero, 0, 0, 0, 0, 12, false, true, 2);
        using var packet = WorldResourceCodec.Encode("session", 1, true, 1, 2, [], [], stations, []);
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out var decoded), Is.True);
        Assert.That(decoded.Stations, Is.EqualTo(new[] { stations[32] }));
        using var rows = packet[8].AsGodotArray();
        using var row = rows[0].AsGodotArray();
        row[10] = true;
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False);
    }

    [Test]
    public void LootRoundTripPreservesStoredItemIdentity()
    {
        var session = Guid.NewGuid().ToString("N");
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        Assert.That(loot.Spawn("iron_ore", 65, new Vector2(120, -3), new Vector2(4, 2)), Is.True);
        var snapshot = loot.Capture();
        using var packet = WorldResourceCodec.Encode(session, 9, true, 0, 1, snapshot, [], [], []);
        AssertScalars(packet);
        using var rows = packet[6].AsGodotArray();
        using var row = rows[0].AsGodotArray();
        Assert.That(row[4].VariantType, Is.EqualTo(Variant.Type.Int));
        Assert.That(row[4].AsInt32(), Is.EqualTo(GameplayDefinitions.Current.Items.GetIndexById("iron_ore")));
        Assert.That(WorldResourceCodec.TryDecode(packet, session, out var decoded), Is.True);
        Assert.That(decoded.Batch, Is.EqualTo(9));
        Assert.That(decoded.Baseline, Is.True);
        Assert.That(decoded.Loot[0].Items.Id, Is.EqualTo(snapshot[0].Items.Id));
        Assert.That(decoded.Loot[0].Items.Slots[0], Is.EqualTo(snapshot[0].Items.Slots[0]));
        Assert.That(decoded.Loot[0].Position, Is.EqualTo(snapshot[0].Position));
        Assert.DoesNotThrow(() => WorldLootStore.Validate(decoded.Loot));
    }

    [Test]
    public void LootRejectsInvalidIndicesNonResourcesAndOversizedStacks()
    {
        using var loot = new WorldLootStore(new ItemStore());
        Assert.That(loot.Spawn("iron_ore", 1, Vector2.Zero, Vector2.Zero), Is.True);
        using var packet = WorldResourceCodec.Encode("session", 1, false, 0, 1, loot.Capture(), [], [], []);
        using var rows = packet[6].AsGodotArray();
        using var row = rows[0].AsGodotArray();
        var items = GameplayDefinitions.Current.Items;
        foreach (var index in new[] { -1, items.All.Count, items.GetIndexById("laser_mk1") })
        {
            row[4] = index;
            Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False, $"Item index {index}");
        }
        row[4] = "iron_ore";
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False);
        row[4] = items.GetIndexById("iron_ore");
        row[5] = items.GetById("iron_ore").StackLimit + 1L;
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False);
    }

    [Test]
    public void BaselineRequiresMatchingSessionValidHeaderAndNoRemovals()
    {
        const string session = "session";
        using var packet = WorldResourceCodec.Encode(session, 1, true, 0, 1, [], [], [], []);
        Assert.That(WorldResourceCodec.TryDecode(packet, "other", out _), Is.False);
        foreach (var (index, value) in new[] { (0, WorldResourceCodec.Version - 1), (0, WorldResourceCodec.Version + 1), (2, 0), (4, 1) })
        {
            var original = packet[index];
            packet[index] = value;
            Assert.That(WorldResourceCodec.TryDecode(packet, session, out _), Is.False, $"Header field {index}");
            packet[index] = original;
        }
        Assert.That(WorldResourceCodec.TryDecode(packet, session, out _), Is.True);
        using var removed = packet[7].AsGodotArray();
        removed.Add(1);
        Assert.That(WorldResourceCodec.TryDecode(packet, session, out _), Is.False);
    }

    private static void AssertScalars(Godot.Collections.Array rows)
    {
        foreach (var value in rows)
        {
            if (value.VariantType == Variant.Type.Array)
            {
                using var nested = value.AsGodotArray();
                AssertScalars(nested);
            }
            else Assert.That(value.VariantType, Is.AnyOf(Variant.Type.Bool, Variant.Type.Int, Variant.Type.Float, Variant.Type.String));
        }
    }
}
