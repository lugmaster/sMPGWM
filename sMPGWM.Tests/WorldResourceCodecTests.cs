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
    public void StationRowsRoundTripPermanentDestructionAndRecoveryClock()
    {
        var station = new SpaceStationSnapshot(12, 0, 8, new Vector2(1200, -42), 0, 0, 12.25, 6, 21.5, false, true, 44);
        using var packet = WorldResourceCodec.Encode("session", 1, true, 0, 1, [], [], [station]);
        AssertScalars(packet);
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out var decoded), Is.True);
        Assert.That(decoded.Stations, Is.EqualTo(new[] { station }));
    }

    [Test]
    public void StationUpdatesRejectNegativeFieldsAndMissingRevision()
    {
        var station = new SpaceStationSnapshot(12, 0, 8, Vector2.Zero, 1200, 0, 15, 6, 21.5, false, false, 44);
        using var packet = WorldResourceCodec.Encode("session", 1, true, 0, 1, [], [], [station]);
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
        using var packet = WorldResourceCodec.Encode("session", 1, true, 1, 2, [], [], stations);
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
        using var packet = WorldResourceCodec.Encode(session, 9, true, 0, 1, snapshot, [], []);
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
        using var packet = WorldResourceCodec.Encode("session", 1, false, 0, 1, loot.Capture(), [], []);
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
        using var packet = WorldResourceCodec.Encode(session, 1, true, 0, 1, [], [], []);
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
