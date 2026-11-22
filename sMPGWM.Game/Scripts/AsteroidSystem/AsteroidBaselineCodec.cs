using System;
using Godot;
using Array = Godot.Collections.Array;
using BeginFields = sMPGWM.Scripts.AsteroidSystem.AsteroidBaselineProtocol.Begin;
using FieldFields = sMPGWM.Scripts.AsteroidSystem.AsteroidBaselineProtocol.Field;
using ChunkFields = sMPGWM.Scripts.AsteroidSystem.AsteroidBaselineProtocol.Chunk;
using InstanceFields = sMPGWM.Scripts.AsteroidSystem.AsteroidBaselineProtocol.Instance;
using ReadyFields = sMPGWM.Scripts.AsteroidSystem.AsteroidBaselineProtocol.Ready;

namespace sMPGWM.Scripts.AsteroidSystem;

internal static class AsteroidBaselineCodec
{
    public static Array EncodeBegin(AsteroidBaseline baseline)
    {
        using var fields = new Array();
        foreach (var field in baseline.Fields)
        {
            using var row = new Array { field.FieldId, field.PresetIndex, field.Center.X, field.Center.Y, field.InstanceCount };
            fields.Add(row);
        }
        return new Array { AsteroidBaselineProtocol.Version, baseline.Session.ToString("N"), baseline.BaselineId,
            baseline.Instances.Count, AsteroidBaselineProtocol.ChunkCount(baseline.Instances.Count), fields };
    }

    public static Array EncodeChunk(AsteroidBaseline baseline, int chunkIndex)
    {
        if (chunkIndex < 0 || chunkIndex >= AsteroidBaselineProtocol.ChunkCount(baseline.Instances.Count))
            throw new ArgumentOutOfRangeException(nameof(chunkIndex));
        using var rows = new Array();
        var end = Math.Min(baseline.Instances.Count, (chunkIndex + 1) * AsteroidBaselineProtocol.RowsPerChunk);
        for (var i = chunkIndex * AsteroidBaselineProtocol.RowsPerChunk; i < end; i++)
        {
            var instance = baseline.Instances[i];
            using var row = new Array { instance.InstanceId, instance.FieldId, instance.AppearanceIndex,
                instance.Position.X, instance.Position.Y, instance.Rotation };
            rows.Add(row);
        }
        return new Array { baseline.Session.ToString("N"), baseline.BaselineId, chunkIndex, rows };
    }

    public static Array EncodeReady(Guid session, long baselineId) => new() { session.ToString("N"), baselineId };

    public static bool TryReadBegin(Array payload, out Guid session, out long baseline, out int total,
        out int chunks, out AsteroidFieldRecord[] fields)
    {
        session = Guid.Empty;
        baseline = 0;
        total = chunks = 0;
        fields = System.Array.Empty<AsteroidFieldRecord>();
        if (payload.Count != BeginFields.Length || !Integer(payload[BeginFields.Version], AsteroidBaselineProtocol.Version,
                AsteroidBaselineProtocol.Version, out _) ||
            !Session(payload[BeginFields.Session], out session) ||
            !Integer(payload[BeginFields.Baseline], 1, long.MaxValue, out baseline) ||
            !Integer(payload[BeginFields.Total], 0, AsteroidBaselineProtocol.MaxInstances, out var instanceCount) ||
            !Integer(payload[BeginFields.Chunks], 0, AsteroidBaselineProtocol.MaxChunks, out var chunkCount) ||
            payload[BeginFields.Fields].VariantType != Variant.Type.Array) return false;
        total = (int)instanceCount;
        chunks = (int)chunkCount;
        if (chunks != AsteroidBaselineProtocol.ChunkCount(total)) return false;
        using var rows = payload[BeginFields.Fields].AsGodotArray();
        if (rows.Count > AsteroidBaselineProtocol.MaxFields || (rows.Count == 0) != (total == 0)) return false;
        var result = new AsteroidFieldRecord[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].VariantType != Variant.Type.Array) return false;
            using var row = rows[i].AsGodotArray();
            if (row.Count != FieldFields.Length || !Integer(row[FieldFields.Id], 1, int.MaxValue, out var id) ||
                !Integer(row[FieldFields.Preset], 0, int.MaxValue, out var preset) ||
                !Integer(row[FieldFields.Count], 2, AsteroidBaselineProtocol.MaxInstances, out var count) ||
                !Number(row[FieldFields.X], out var x) || !Number(row[FieldFields.Y], out var y)) return false;
            result[i] = new AsteroidFieldRecord((int)id, (int)preset, new Vector2(x, y), (int)count);
        }
        fields = result;
        return true;
    }

    public static bool TryReadChunk(Array payload, out Guid session, out long baseline, out int index,
        out AsteroidInstanceRecord[] instances)
    {
        session = Guid.Empty;
        baseline = 0;
        index = 0;
        instances = System.Array.Empty<AsteroidInstanceRecord>();
        if (payload.Count != ChunkFields.Length || !Session(payload[ChunkFields.Session], out session) ||
            !Integer(payload[ChunkFields.Baseline], 1, long.MaxValue, out baseline) ||
            !Integer(payload[ChunkFields.Index], 0, AsteroidBaselineProtocol.MaxChunks - 1, out var chunk) ||
            payload[ChunkFields.Rows].VariantType != Variant.Type.Array) return false;
        index = (int)chunk;
        using var rows = payload[ChunkFields.Rows].AsGodotArray();
        if (rows.Count < 1 || rows.Count > AsteroidBaselineProtocol.RowsPerChunk) return false;
        var result = new AsteroidInstanceRecord[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].VariantType != Variant.Type.Array) return false;
            using var row = rows[i].AsGodotArray();
            if (row.Count != InstanceFields.Length || !Integer(row[InstanceFields.Id], 1, long.MaxValue - 1, out var id) ||
                !Integer(row[InstanceFields.Field], 1, int.MaxValue, out var field) ||
                !Integer(row[InstanceFields.Appearance], 0, int.MaxValue, out var appearance) ||
                !Number(row[InstanceFields.X], out var x) || !Number(row[InstanceFields.Y], out var y) ||
                !Number(row[InstanceFields.Rotation], out var rotation)) return false;
            result[i] = new AsteroidInstanceRecord(id, (int)field, (int)appearance, new Vector2(x, y), rotation);
        }
        instances = result;
        return true;
    }

    public static bool TryReadReady(Array payload, out Guid session, out long baseline)
    {
        session = Guid.Empty;
        baseline = 0;
        return payload.Count == ReadyFields.Length && Session(payload[ReadyFields.Session], out session) &&
            Integer(payload[ReadyFields.Baseline], 1, long.MaxValue, out baseline);
    }

    private static bool Session(Variant value, out Guid session)
    {
        session = Guid.Empty;
        return value.VariantType == Variant.Type.String && Guid.TryParseExact(value.AsString(), "N", out session) && session != Guid.Empty;
    }

    private static bool Integer(Variant value, long min, long max, out long number)
    {
        number = 0;
        if (value.VariantType != Variant.Type.Int) return false;
        number = value.AsInt64();
        return number >= min && number <= max;
    }

    private static bool Number(Variant value, out float number)
    {
        number = 0;
        if (value.VariantType is not (Variant.Type.Float or Variant.Type.Int)) return false;
        number = value.AsSingle();
        return float.IsFinite(number);
    }
}
