using Godot;
using sMPGWM.Scripts.AsteroidSystem;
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
        var station = new SpaceStationSnapshot(12, 0, 8, new Vector2(1200, -42), 0, 0, 6, 21.5, false, true, 44);
        using var packet = WorldResourceCodec.Encode("session", 1, true, 0, 1, [], [], [], [station]);
        AssertScalars(packet);
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out var decoded), Is.True);
        Assert.That(decoded.Stations, Is.EqualTo(new[] { station }));
    }

    [TestCase(0, -1)]
    [TestCase(1, -1)]
    [TestCase(2, -1)]
    [TestCase(5, -1)]
    [TestCase(6, -1)]
    [TestCase(7, -1)]
    [TestCase(8, -1)]
    [TestCase(11, 0)]
    public void InvalidStationScalarsAreRejected(int index, int value)
    {
        var station = new SpaceStationSnapshot(12, 0, 8, Vector2.Zero, 1200, 0, 6, 21.5, false, false, 44);
        using var packet = WorldResourceCodec.Encode("session", 1, true, 0, 1, [], [], [], [station]);
        using var rows = packet[9].AsGodotArray();
        using var row = rows[0].AsGodotArray();
        row[index] = value;
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False);
    }

    [Test]
    public void StationChunkingIncludesLastRowAndRejectsActiveTombstone()
    {
        var stations = new SpaceStationSnapshot[33];
        for (var i = 0; i < stations.Length; i++)
            stations[i] = new(i + 1, 0, i, Vector2.Zero, 0, 0, 0, 12, false, true, 2);
        using var packet = WorldResourceCodec.Encode("session", 1, true, 1, 2, [], [], [], stations);
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out var decoded), Is.True);
        Assert.That(decoded.Stations, Is.EqualTo(new[] { stations[32] }));
        using var rows = packet[9].AsGodotArray();
        using var row = rows[0].AsGodotArray();
        row[9] = true;
        Assert.That(WorldResourceCodec.TryDecode(packet, "session", out _), Is.False);
    }

    [Test]
    public void MiningAndLootRoundTripWithoutLosingFractionalHarvestOrStoredItemIdentity()
    {
        var session = Guid.NewGuid().ToString("N");
        var mining = new AsteroidMiningSnapshot(1, 100, 90, 100, 1, 1000.25m, true, 3, 7, -1);
        var store = new ItemStore();
        using var loot = new WorldLootStore(store);
        Assert.That(loot.Spawn("iron_ore", 65, new Vector2(120, -3), new Vector2(4, 2)), Is.True);
        var snapshot = loot.Capture();
        using var packet = WorldResourceCodec.Encode(session, 9, true, 0, 1, [mining], snapshot, [], []);
        AssertScalars(packet);
        Assert.That(WorldResourceCodec.TryDecode(packet, session, out var decoded), Is.True);
        Assert.That(decoded.Batch, Is.EqualTo(9));
        Assert.That(decoded.Baseline, Is.True);
        Assert.That(decoded.Asteroids, Is.EqualTo(new[] { mining }));
        Assert.That(decoded.Loot[0].Items.Id, Is.EqualTo(snapshot[0].Items.Id));
        Assert.That(decoded.Loot[0].Items.Slots[0], Is.EqualTo(snapshot[0].Items.Slots[0]));
        Assert.That(decoded.Loot[0].Position, Is.EqualTo(snapshot[0].Position));
        Assert.DoesNotThrow(() => WorldLootStore.Validate(decoded.Loot));
    }

    [Test]
    public void ChunkingBoundsEveryRowCollectionAndPreservesDepletedLifecycle()
    {
        var session = Guid.NewGuid().ToString("N");
        var states = new AsteroidMiningSnapshot[33];
        for (var i = 0; i < states.Length; i++) states[i] = new(i + 1, 100, 0, 100, 10, 0, false, 4, 31, 10890);
        using var packet = WorldResourceCodec.Encode(session, 2, true, 1, 2, states, [], [], []);
        Assert.That(WorldResourceCodec.TryDecode(packet, session, out var decoded), Is.True);
        Assert.That(decoded.Asteroids, Is.EqualTo(new[] { states[32] }));
        Assert.That(decoded.Index, Is.EqualTo(1));
        Assert.That(decoded.Chunks, Is.EqualTo(2));
    }

    [TestCase("session")]
    [TestCase("version")]
    [TestCase("batch")]
    [TestCase("chunk")]
    [TestCase("hardness")]
    [TestCase("remainder")]
    [TestCase("generation")]
    [TestCase("oversize")]
    [TestCase("baselineRemoval")]
    public void InvalidResourceStateIsRejected(string mutation)
    {
        var session = Guid.NewGuid().ToString("N");
        var mining = new AsteroidMiningSnapshot(1, 100, 100, 100, 0, 0, true, 1, 1, -1);
        using var packet = WorldResourceCodec.Encode(session, 1, true, 0, 1, [mining], [], [], []);
        using var rows = packet[6].AsGodotArray();
        using var row = rows[0].AsGodotArray();
        switch (mutation)
        {
            case "session": packet[1] = Guid.NewGuid().ToString("N"); break;
            case "version": packet[0] = WorldResourceCodec.Version + 1; break;
            case "batch": packet[2] = 0; break;
            case "chunk": packet[4] = 1; break;
            case "hardness": row[2] = double.NaN; break;
            case "remainder": row[5] = "5500"; break;
            case "generation": row[7] = 0; break;
            case "oversize": for (var i = 0; i < 32; i++) rows.Add(row); break;
            case "baselineRemoval": using (var removed = packet[8].AsGodotArray()) removed.Add(1); break;
        }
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
