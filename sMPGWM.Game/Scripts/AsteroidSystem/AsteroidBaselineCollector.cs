using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

internal sealed class AsteroidBaselineCollector(Guid session, AsteroidCatalogue catalogue)
{
    private AsteroidFieldRecord[]? _fields;
    private AsteroidInstanceRecord[]? _records;
    private bool[]? _chunks;
    private HashSet<long>? _identities;
    private Dictionary<int, int>? _remaining;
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
        try { AsteroidPopulationValidator.ValidateFields(catalogue, fields, total); }
        catch (ArgumentException error) { return Reject(error.Message); }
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
        _records = new AsteroidInstanceRecord[total];
        _chunks = new bool[chunks];
        _identities = new HashSet<long>(total);
        _remaining = new Dictionary<int, int>(fields.Count);
        foreach (var field in _fields) _remaining.Add(field.FieldId, field.InstanceCount);
        if (total != 0) return AsteroidBaselineAdmission.Accepted;
        Completed = AsteroidBaseline.FromValidatedCollection(session, baseline, _fields, _records);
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
        var offset = chunk * AsteroidBaselineProtocol.RowsPerChunk;
        if (_chunks[chunk])
        {
            for (var i = 0; i < rows.Count; i++)
                if (rows[i] != _records![offset + i]) return Reject("Conflicting duplicate asteroid chunk.");
            return Completed == null ? AsteroidBaselineAdmission.Accepted : AsteroidBaselineAdmission.Complete;
        }
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            try { AsteroidPopulationValidator.ValidateInstance(catalogue, _fields, row); }
            catch (ArgumentException error) { return Reject(error.Message); }
            if (!_identities!.Add(row.InstanceId)) return Reject("Duplicate asteroid instance identity.");
            var remaining = _remaining![row.FieldId] - 1;
            if (remaining < 0) return Reject("Asteroid field count exceeds its declaration.");
            _remaining[row.FieldId] = remaining;
            _records![offset + i] = row;
        }
        _chunks[chunk] = true;
        if (++_received != _chunks.Length) return AsteroidBaselineAdmission.Accepted;
        Completed = AsteroidBaseline.FromValidatedCollection(session, baseline, _fields, _records!);
        return AsteroidBaselineAdmission.Complete;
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
        _records = null;
        _identities = null;
        _remaining = null;
        Completed = null;
        _total = _received = 0;
        Error = string.Empty;
    }
}
