using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidFieldArrangement
{
    public int FieldId { get; }
    public IReadOnlyList<AsteroidInstanceRecord> Records { get; }
    private readonly AsteroidInstanceRecord[] _records;

    internal AsteroidFieldArrangement(int fieldId, AsteroidInstanceRecord[] records)
    {
        foreach (var record in records)
            if (record.FieldId != fieldId) throw new ArgumentException("Arrangement records must retain field identity.");
        FieldId = fieldId;
        _records = (AsteroidInstanceRecord[])records.Clone();
        Records = Array.AsReadOnly(_records);
    }

    internal AsteroidInstanceRecord[] GetRecords() => _records;
}
