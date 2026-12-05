using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed class AsteroidBaseline
{
    public Guid Session { get; }
    public long BaselineId { get; }
    public IReadOnlyList<AsteroidFieldRecord> Fields { get; }
    public IReadOnlyList<AsteroidInstanceRecord> Instances { get; }

    // Inputs must already be validated and remain immutable for this baseline's lifetime.
    internal static AsteroidBaseline FromValidatedCollection(Guid session, long baselineId,
        AsteroidFieldRecord[] fields, AsteroidInstanceRecord[] instances) =>
        new(session, baselineId, Array.AsReadOnly(fields), Array.AsReadOnly(instances));

    private AsteroidBaseline(Guid session, long baselineId,
        System.Collections.ObjectModel.ReadOnlyCollection<AsteroidFieldRecord> fields,
        System.Collections.ObjectModel.ReadOnlyCollection<AsteroidInstanceRecord> instances)
    {
        Session = session;
        BaselineId = baselineId;
        Fields = fields;
        Instances = instances;
    }

    public AsteroidBaseline(Guid session, long baselineId, IReadOnlyList<AsteroidFieldRecord> fields,
        IReadOnlyList<AsteroidInstanceRecord> instances)
    {
        if (session == Guid.Empty || baselineId <= 0 || fields.Count > AsteroidBaselineProtocol.MaxFields ||
            instances.Count > AsteroidBaselineProtocol.MaxInstances || (fields.Count == 0) != (instances.Count == 0))
            throw new ArgumentException("Invalid asteroid baseline envelope.");
        var fieldCounts = new Dictionary<int, int>(fields.Count);
        var total = 0;
        foreach (var field in fields)
        {
            if (field == null || field.FieldId <= 0 || field.PresetIndex < 0 || !field.Center.IsFinite() ||
                field.InstanceCount < 2 || field.InstanceCount > AsteroidBaselineProtocol.MaxInstances ||
                !fieldCounts.TryAdd(field.FieldId, 0))
                throw new ArgumentException("Invalid asteroid baseline field.");
            total += field.InstanceCount;
        }
        if (total != instances.Count) throw new ArgumentException("Asteroid field counts do not match the population.");
        var ids = new HashSet<long>();
        foreach (var instance in instances)
        {
            if (instance == null || instance.InstanceId <= 0 || instance.InstanceId == long.MaxValue || !ids.Add(instance.InstanceId) ||
                instance.AppearanceIndex < 0 || !instance.Position.IsFinite() || !float.IsFinite(instance.Rotation) ||
                !fieldCounts.TryGetValue(instance.FieldId, out var count))
                throw new ArgumentException("Invalid asteroid baseline instance.");
            fieldCounts[instance.FieldId] = count + 1;
        }
        foreach (var field in fields)
            if (fieldCounts[field.FieldId] != field.InstanceCount)
                throw new ArgumentException("Asteroid instance counts do not match their fields.");
        Session = session;
        BaselineId = baselineId;
        var fieldCopy = new AsteroidFieldRecord[fields.Count];
        for (var i = 0; i < fieldCopy.Length; i++) fieldCopy[i] = fields[i];
        var instanceCopy = new AsteroidInstanceRecord[instances.Count];
        for (var i = 0; i < instanceCopy.Length; i++) instanceCopy[i] = instances[i];
        Fields = Array.AsReadOnly(fieldCopy);
        Instances = Array.AsReadOnly(instanceCopy);
    }
}
