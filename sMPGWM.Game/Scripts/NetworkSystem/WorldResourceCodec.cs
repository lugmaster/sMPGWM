using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class WorldResourceCodec
{
    internal const int Version = 7, RowsPerChunk = 32;
    internal const int MaxChunks = WorldLootStore.MaxDrops / RowsPerChunk;
    private const int HeaderLength = 10, LootLength = 11, StationLength = 14, MotionStride = 7;

    internal static Array Encode(string session, long batch, bool baseline, int index, int chunks,
        IReadOnlyList<WorldLootSnapshot> loot, IReadOnlyList<long> removed, IReadOnlyList<SpaceStationSnapshot> stations,
        IReadOnlyList<WorldLootMotion> motion)
    {
        using var lootRows = new Array();
        using var removedRows = new Array();
        using var stationRows = new Array();
        using var motionRows = new Array();
        var offset = index * RowsPerChunk;
        for (var i = offset; i < Math.Min(offset + RowsPerChunk, loot.Count); i++)
        {
            var d = loot[i];
            var item = d.Items.Slots[0]!;
            using var row = new Array { d.Id, checked((long)d.Items.Id.Value), d.Items.Revision,
                checked((long)item.Id.Value), GameplayDefinitions.Current.Items.GetIndexById(item.DefinitionId), item.Count,
                d.Position.X, d.Position.Y, d.Drift.X, d.Drift.Y, d.Revision };
            lootRows.Add(row);
        }
        for (var i = offset; i < Math.Min(offset + RowsPerChunk, removed.Count); i++) removedRows.Add(removed[i]);
        for (var i = offset; i < Math.Min(offset + RowsPerChunk, stations.Count); i++)
        {
            var station = stations[i];
            using var row = new Array { station.Id, station.DefinitionIndex, station.PlanetId,
                station.Position.X, station.Position.Y, station.Health, station.Shield, station.Energy,
                station.ShieldDowntimeRemaining, station.LastRefreshTime, station.Active,
                station.Destroyed, station.Revision, station.ShieldRecoveryRestored ?? -1d };
            stationRows.Add(row);
        }
        var moving = Math.Clamp(motion.Count - offset, 0, RowsPerChunk);
        motionRows.Resize(moving * MotionStride);
        for (var i = 0; i < moving; i++)
        {
            var row = motion[offset + i];
            var start = i * MotionStride;
            motionRows[start] = row.Id;
            motionRows[start + 1] = row.Revision;
            motionRows[start + 2] = row.ContainerRevision;
            motionRows[start + 3] = row.Position.X;
            motionRows[start + 4] = row.Position.Y;
            motionRows[start + 5] = row.Drift.X;
            motionRows[start + 6] = row.Drift.Y;
        }
        return new Array { Version, session, batch, baseline, index, chunks, lootRows, removedRows, stationRows, motionRows };
    }

    internal static bool TryDecode(Array payload, string expectedSession, out WorldResourcePacket packet)
    {
        packet = default;
        if (payload.Count != HeaderLength || !Int(payload[0], Version, Version, out _) ||
            payload[1].VariantType != Variant.Type.String || payload[1].AsString() != expectedSession ||
            !Int(payload[2], 1, long.MaxValue - 1, out var batch) || payload[3].VariantType != Variant.Type.Bool ||
            !Int(payload[4], 0, MaxChunks - 1, out var index) || !Int(payload[5], 1, MaxChunks, out var chunks) || index >= chunks ||
            payload[6].VariantType != Variant.Type.Array || payload[7].VariantType != Variant.Type.Array ||
            payload[8].VariantType != Variant.Type.Array || payload[9].VariantType != Variant.Type.Array) return false;
        using var lootRows = payload[6].AsGodotArray();
        using var removedRows = payload[7].AsGodotArray();
        using var stationRows = payload[8].AsGodotArray();
        using var motionRows = payload[9].AsGodotArray();
        if (stationRows.Count > RowsPerChunk || lootRows.Count > RowsPerChunk || removedRows.Count > RowsPerChunk ||
            motionRows.Count > RowsPerChunk * MotionStride || motionRows.Count % MotionStride != 0 ||
            payload[3].AsBool() && (removedRows.Count != 0 || motionRows.Count != 0)) return false;
        var loot = lootRows.Count == 0 ? [] : new WorldLootSnapshot[lootRows.Count];
        var removed = removedRows.Count == 0 ? [] : new long[removedRows.Count];
        var stations = stationRows.Count == 0 ? [] : new SpaceStationSnapshot[stationRows.Count];
        var motion = motionRows.Count == 0 ? [] : new WorldLootMotion[motionRows.Count / MotionStride];
        for (var i = 0; i < motion.Length; i++)
        {
            var start = i * MotionStride;
            if (!Int(motionRows[start], 1, long.MaxValue - 1, out var id) ||
                !Int(motionRows[start + 1], 1, long.MaxValue - 1, out var revision) ||
                !Int(motionRows[start + 2], 1, long.MaxValue - 1, out var containerRevision) ||
                !TryReadMotion(motionRows, start + 3, out var position, out var drift)) return false;
            motion[i] = new(id, revision, containerRevision, position, drift);
        }
        for (var i = 0; i < loot.Length; i++)
        {
            if (lootRows[i].VariantType != Variant.Type.Array) return false;
            using var row = lootRows[i].AsGodotArray();
            var items = GameplayDefinitions.Current.Items.All;
            if (row.Count != LootLength || !Int(row[0], 1, long.MaxValue - 1, out var id) ||
                !Int(row[1], 1, long.MaxValue - 1, out var container) || !Int(row[2], 1, long.MaxValue - 1, out var containerRevision) ||
                !Int(row[3], 1, long.MaxValue - 1, out var itemId) || !Int(row[4], 0, items.Count - 1, out var itemIndex) ||
                items[(int)itemIndex] is not ResourceItemDefinition definition || !Int(row[5], 1, definition.StackLimit, out var quantity) ||
                !TryReadMotion(row, 6, out var position, out var drift) ||
                !Int(row[10], 1, long.MaxValue - 1, out var revision)) return false;
            var item = new ItemEntity(ItemEntityId.FromNetwork(itemId), definition, (int)quantity);
            loot[i] = new(id, new ItemContainerState(new((ulong)container), containerRevision, 0, [item]), position, drift, revision);
        }
        for (var i = 0; i < removed.Length; i++)
            if (!Int(removedRows[i], 1, long.MaxValue - 1, out removed[i])) return false;
        for (var i = 0; i < stations.Length; i++)
        {
            if (stationRows[i].VariantType != Variant.Type.Array) return false;
            using var row = stationRows[i].AsGodotArray();
            if (row.Count != StationLength || !Int(row[0], 1, long.MaxValue - 1, out var id) ||
                !Int(row[1], 0, int.MaxValue, out var definition) || !Int(row[2], 0, int.MaxValue, out var planet) ||
                !Number(row[3], out var x) || !Number(row[4], out var y) ||
                !Number(row[5], out var health) || !Number(row[6], out var shield) ||
                !Number(row[7], out var energy) || !Number(row[8], out var downtime) || !Number(row[9], out var refreshTime) ||
                row[10].VariantType != Variant.Type.Bool || row[11].VariantType != Variant.Type.Bool ||
                !Int(row[12], 1, long.MaxValue - 1, out var revision) || !Number(row[13], out var restored)) return false;
            var station = new SpaceStationSnapshot(id, (int)definition, (int)planet, new Vector2((float)x, (float)y),
                health, shield, energy, downtime, refreshTime, row[10].AsBool(), row[11].AsBool(), revision)
                { ShieldRecoveryRestored = restored == -1 ? null : restored };
            if (!station.IsValid) return false;
            stations[i] = station;
        }
        packet = new(batch, payload[3].AsBool(), (int)index, (int)chunks, loot, removed, stations, motion);
        return true;
    }

    private static bool TryReadMotion(Array row, int start, out Vector2 position, out Vector2 drift)
    {
        position = drift = default;
        if (!Number(row[start], out var x) || !Number(row[start + 1], out var y) ||
            !Number(row[start + 2], out var dx) || !Number(row[start + 3], out var dy)) return false;
        position = new((float)x, (float)y);
        drift = new((float)dx, (float)dy);
        return position.IsFinite() && drift.IsFinite();
    }

    private static bool Int(Variant value, long min, long max, out long result)
    {
        result = 0;
        if (value.VariantType != Variant.Type.Int) return false;
        result = value.AsInt64();
        return result >= min && result <= max;
    }

    private static bool Number(Variant value, out double result)
    {
        result = 0;
        if (value.VariantType is not (Variant.Type.Float or Variant.Type.Int)) return false;
        result = value.AsDouble();
        return double.IsFinite(result);
    }
}
