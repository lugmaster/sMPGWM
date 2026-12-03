using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class WorldResourceCodec
{
    internal const int Version = 2, RowsPerChunk = 32, MaxDrops = 16384;
    internal const int MaxChunks = MaxDrops / RowsPerChunk;
    private const int HeaderLength = 10, AsteroidLength = 10, LootLength = 11, StationLength = 12;

    internal static Array Encode(string session, long batch, bool baseline, int index, int chunks,
        IReadOnlyList<AsteroidMiningSnapshot> asteroids, IReadOnlyList<WorldLootSnapshot> loot, IReadOnlyList<long> removed, IReadOnlyList<SpaceStationSnapshot> stations)
    {
        using var asteroidRows = new Array();
        using var lootRows = new Array();
        using var removedRows = new Array();
        using var stationRows = new Array();
        var offset = index * RowsPerChunk;
        for (var i = offset; i < Math.Min(offset + RowsPerChunk, asteroids.Count); i++)
        {
            var a = asteroids[i];
            using var row = new Array { a.Id, a.InitialHardness, a.CurrentHardness, a.InitialResourceAmount,
                a.ProcessedThreshold, a.YieldRemainder.ToString(CultureInfo.InvariantCulture), a.Active,
                a.Generation, a.Revision, a.RespawnTick };
            asteroidRows.Add(row);
        }
        for (var i = offset; i < Math.Min(offset + RowsPerChunk, loot.Count); i++)
        {
            var d = loot[i];
            var item = d.Items.Slots[0]!;
            using var row = new Array { d.Id, checked((long)d.Items.Id.Value), d.Items.Revision,
                checked((long)item.Id.Value), item.DefinitionId, item.Count,
                d.Position.X, d.Position.Y, d.Drift.X, d.Drift.Y, d.Revision };
            lootRows.Add(row);
        }
        for (var i = offset; i < Math.Min(offset + RowsPerChunk, removed.Count); i++) removedRows.Add(removed[i]);
        for (var i = offset; i < Math.Min(offset + RowsPerChunk, stations.Count); i++)
        {
            var station = stations[i];
            using var row = new Array { station.Id, station.DefinitionIndex, station.PlanetId,
                station.Position.X, station.Position.Y, station.Health, station.Shield,
                station.ShieldDowntimeRemaining, station.LastRefreshTime, station.Active,
                station.Destroyed, station.Revision };
            stationRows.Add(row);
        }
        return new Array { Version, session, batch, baseline, index, chunks, asteroidRows, lootRows, removedRows, stationRows };
    }

    internal static bool TryDecode(Array payload, string expectedSession, out WorldResourcePacket packet)
    {
        packet = null!;
        if (payload.Count != HeaderLength || !Int(payload[0], 1, Version, out var version) || version != Version ||
            payload[1].VariantType != Variant.Type.String || payload[1].AsString() != expectedSession ||
            !Int(payload[2], 1, long.MaxValue - 1, out var batch) || payload[3].VariantType != Variant.Type.Bool ||
            !Int(payload[4], 0, MaxChunks - 1, out var index) || !Int(payload[5], 1, MaxChunks, out var chunks) || index >= chunks ||
            payload[6].VariantType != Variant.Type.Array || payload[7].VariantType != Variant.Type.Array ||
            payload[8].VariantType != Variant.Type.Array || payload[9].VariantType != Variant.Type.Array) return false;
        using var asteroidRows = payload[6].AsGodotArray();
        using var lootRows = payload[7].AsGodotArray();
        using var removedRows = payload[8].AsGodotArray();
        using var stationRows = payload[9].AsGodotArray();
        if (stationRows.Count > RowsPerChunk || asteroidRows.Count > RowsPerChunk || lootRows.Count > RowsPerChunk || removedRows.Count > RowsPerChunk ||
            payload[3].AsBool() && removedRows.Count != 0) return false;
        var asteroids = new AsteroidMiningSnapshot[asteroidRows.Count];
        var loot = new WorldLootSnapshot[lootRows.Count];
        var removed = new long[removedRows.Count];
        var stations = new SpaceStationSnapshot[stationRows.Count];
        for (var i = 0; i < asteroids.Length; i++)
        {
            if (asteroidRows[i].VariantType != Variant.Type.Array) return false;
            using var row = asteroidRows[i].AsGodotArray();
            if (row.Count != AsteroidLength || !Int(row[0], 1, long.MaxValue - 1, out var id) ||
                !Number(row[1], out var initial) || !Number(row[2], out var current) ||
                !Int(row[3], 0, int.MaxValue, out var amount) || !Int(row[4], 0, 10, out var threshold) ||
                row[5].VariantType != Variant.Type.String || row[5].AsString().Length > 64 ||
                !decimal.TryParse(row[5].AsString(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var remainder) ||
                row[6].VariantType != Variant.Type.Bool || !Int(row[7], 1, long.MaxValue - 1, out var generation) ||
                !Int(row[8], 1, long.MaxValue - 1, out var revision) || !Int(row[9], -1, long.MaxValue - 1, out var deadline)) return false;
            var state = new AsteroidMiningSnapshot(id, initial, current, (int)amount, (int)threshold, remainder,
                row[6].AsBool(), generation, revision, deadline);
            if (!AsteroidMiningState.IsValid(state)) return false;
            asteroids[i] = state;
        }
        for (var i = 0; i < loot.Length; i++)
        {
            if (lootRows[i].VariantType != Variant.Type.Array) return false;
            using var row = lootRows[i].AsGodotArray();
            if (row.Count != LootLength || !Int(row[0], 1, long.MaxValue - 1, out var id) ||
                !Int(row[1], 1, long.MaxValue - 1, out var container) || !Int(row[2], 1, long.MaxValue - 1, out var containerRevision) ||
                !Int(row[3], 1, long.MaxValue - 1, out var itemId) || row[4].VariantType != Variant.Type.String ||
                row[4].AsString().Length > 128 || !Int(row[5], 1, int.MaxValue, out var quantity) ||
                !Number(row[6], out var x) || !Number(row[7], out var y) ||
                !Number(row[8], out var dx) || !Number(row[9], out var dy) ||
                !Int(row[10], 1, long.MaxValue - 1, out var revision) ||
                !GameplayDefinitions.Current.Items.TryGetById(row[4].AsString(), out var definition) ||
                definition is not ResourceItemDefinition || quantity > definition.StackLimit) return false;
            var position = new Vector2((float)x, (float)y);
            var drift = new Vector2((float)dx, (float)dy);
            if (!position.IsFinite() || !drift.IsFinite()) return false;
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
                !Number(row[7], out var downtime) || !Number(row[8], out var refreshTime) ||
                row[9].VariantType != Variant.Type.Bool || row[10].VariantType != Variant.Type.Bool ||
                !Int(row[11], 1, long.MaxValue - 1, out var revision)) return false;
            var station = new SpaceStationSnapshot(id, (int)definition, (int)planet, new Vector2((float)x, (float)y),
                health, shield, downtime, refreshTime, row[9].AsBool(), row[10].AsBool(), revision);
            if (!station.IsValid) return false;
            stations[i] = station;
        }
        packet = new(batch, payload[3].AsBool(), (int)index, (int)chunks, asteroids, loot, removed, stations);
        return true;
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
