using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

internal sealed class AsteroidBaselineCollector(Guid session, AsteroidCatalogue catalogue)
{
    private AsteroidFieldRecord[]? _fields;
    private AsteroidInstanceRecord[]?[]? _chunks;
    private int _total;
    private int _received;
    private long _baseline;
    public AsteroidBaseline? Completed { get; private set; }
    public string Error { get; private set; } = string.Empty;

    public AsteroidBaselineAdmission Begin(int sender, int version, Guid messageSession, long baseline,
        int total, int chunks, IReadOnlyList<AsteroidFieldRecord> fields)
    {
        if (sender != 1 || messageSession != session || baseline < _baseline) return AsteroidBaselineAdmission.Ignored;
        if (version != AsteroidBaselineProtocol.Version || session == Guid.Empty || baseline <= 0 ||
            total < 0 || total > AsteroidBaselineProtocol.MaxInstances || chunks != AsteroidBaselineProtocol.ChunkCount(total) ||
            fields.Count > AsteroidBaselineProtocol.MaxFields || (total == 0) != (fields.Count == 0))
            return Reject("Invalid asteroid baseline envelope.");
        var count = 0;
        var fieldIds = new HashSet<int>();
        foreach (var field in fields)
        {
            if (field == null || field.FieldId <= 0 || !fieldIds.Add(field.FieldId) || !field.Center.IsFinite() ||
                field.PresetIndex < 0 || field.PresetIndex >= catalogue.Fields.Count || field.InstanceCount < 2 ||
                field.InstanceCount > AsteroidBaselineProtocol.MaxInstances)
                return Reject("Invalid or duplicate asteroid field.");
            count += field.InstanceCount;
        }
        if (count != total) return Reject("Asteroid field counts do not match the baseline total.");
        if (baseline == _baseline && _fields != null)
        {
            if (total != _total || fields.Count != _fields.Length) return Reject("Conflicting asteroid baseline begin.");
            for (var i = 0; i < fields.Count; i++)
                if (fields[i] != _fields[i]) return Reject("Conflicting asteroid baseline begin.");
            return Completed == null ? AsteroidBaselineAdmission.Accepted : AsteroidBaselineAdmission.Complete;
        }
        _baseline = baseline;
        _total = total;
        _received = 0;
        Completed = null;
        Error = string.Empty;
        _fields = new AsteroidFieldRecord[fields.Count];
        for (var i = 0; i < fields.Count; i++) _fields[i] = fields[i];
        _chunks = new AsteroidInstanceRecord[chunks][];
        if (total != 0) return AsteroidBaselineAdmission.Accepted;
        Completed = new AsteroidBaseline(session, baseline, _fields, Array.Empty<AsteroidInstanceRecord>());
        return AsteroidBaselineAdmission.Complete;
    }

    public AsteroidBaselineAdmission Chunk(int sender, Guid messageSession, long baseline, int chunk,
        IReadOnlyList<AsteroidInstanceRecord> rows)
    {
        if (sender != 1 || messageSession != session || baseline != _baseline || _fields == null || _chunks == null)
            return AsteroidBaselineAdmission.Ignored;
        if (chunk < 0 || chunk >= _chunks.Length || rows.Count != Math.Min(AsteroidBaselineProtocol.RowsPerChunk,
                _total - chunk * AsteroidBaselineProtocol.RowsPerChunk))
            return Reject("Invalid asteroid chunk index or row count.");
        if (_chunks[chunk] is { } previous)
        {
            for (var i = 0; i < rows.Count; i++)
                if (rows[i] != previous[i]) return Reject("Conflicting duplicate asteroid chunk.");
            return Completed == null ? AsteroidBaselineAdmission.Accepted : AsteroidBaselineAdmission.Complete;
        }
        var copy = new AsteroidInstanceRecord[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row == null || row.InstanceId <= 0 || row.InstanceId == long.MaxValue || !row.Position.IsFinite() ||
                !float.IsFinite(row.Rotation) || row.AppearanceIndex < 0 || row.AppearanceIndex >= catalogue.Appearances.Count)
                return Reject("Invalid asteroid instance identity, appearance or transform.");
            var field = FindField(row.FieldId);
            if (field == null || !BelongsToPreset(row.AppearanceIndex, field.PresetIndex))
                return Reject("Asteroid instance references an unknown field or incompatible family.");
            copy[i] = row;
        }
        _chunks[chunk] = copy;
        if (++_received != _chunks.Length) return AsteroidBaselineAdmission.Accepted;
        var all = new AsteroidInstanceRecord[_total];
        var ids = new HashSet<long>();
        var counts = new int[_fields.Length];
        var hasPlain = new bool[_fields.Length];
        var hasResource = new bool[_fields.Length];
        var next = 0;
        foreach (var part in _chunks)
            foreach (var row in part!)
            {
                if (!ids.Add(row.InstanceId)) return Reject("Duplicate asteroid instance identity.");
                all[next++] = row;
                for (var i = 0; i < _fields.Length; i++)
                    if (row.FieldId == _fields[i].FieldId)
                    {
                        counts[i]++;
                        if (catalogue.Appearances[row.AppearanceIndex].TypeId == "plain") hasPlain[i] = true;
                        else hasResource[i] = true;
                        break;
                    }
            }
        for (var i = 0; i < counts.Length; i++)
            if (counts[i] != _fields[i].InstanceCount) return Reject("Asteroid instance counts do not match their fields.");
            else if (!hasPlain[i] || !hasResource[i]) return Reject("Each asteroid field requires plain and resource instances.");
        Completed = new AsteroidBaseline(session, baseline, _fields, all);
        return AsteroidBaselineAdmission.Complete;
    }

    private AsteroidFieldRecord? FindField(int id)
    {
        foreach (var field in _fields!) if (field.FieldId == id) return field;
        return null;
    }

    private bool BelongsToPreset(int appearanceIndex, int presetIndex)
    {
        var appearance = catalogue.Appearances[appearanceIndex];
        var preset = catalogue.Fields[presetIndex];
        if (appearance.AtlasId != preset.AtlasId || appearance.ArchetypeId != preset.ArchetypeId) return false;
        foreach (var member in preset.Families)
            if (catalogue.Families[member.FamilyIndex].TypeId == appearance.TypeId) return true;
        return false;
    }

    private AsteroidBaselineAdmission Reject(string reason)
    {
        Reset();
        Error = reason;
        return AsteroidBaselineAdmission.Rejected;
    }

    public void Reset()
    {
        _fields = null;
        _chunks = null;
        Completed = null;
        _total = _received = 0;
        Error = string.Empty;
    }
}
