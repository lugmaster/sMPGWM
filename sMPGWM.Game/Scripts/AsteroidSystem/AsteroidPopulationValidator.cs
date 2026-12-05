using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidPopulationValidator
{
    public static bool MatchesDescriptor(AsteroidFieldRecord field, IReadOnlyList<AsteroidFieldRecord> descriptors)
    {
        foreach (var descriptor in descriptors)
            if (descriptor.FieldId == field.FieldId) return descriptor == field;
        return false;
    }

    public static void Validate(AsteroidCatalogue catalogue, IReadOnlyList<AsteroidFieldRecord> fields,
        IReadOnlyList<AsteroidInstanceRecord> instances)
    {
        ValidateFields(catalogue, fields, instances.Count);
        var counts = new Dictionary<int, int>(fields.Count);
        var ids = new HashSet<long>();
        foreach (var field in fields) counts.Add(field.FieldId, 0);
        foreach (var row in instances)
        {
            ValidateInstance(catalogue, fields, row);
            if (!ids.Add(row.InstanceId)) throw new ArgumentException("Duplicate asteroid instance identity.");
            counts[row.FieldId]++;
        }
        foreach (var field in fields)
            if (counts[field.FieldId] != field.InstanceCount)
                throw new ArgumentException("Asteroid instance counts do not match their fields.");
    }

    internal static void ValidateFields(AsteroidCatalogue catalogue, IReadOnlyList<AsteroidFieldRecord> fields, int total)
    {
        if (total < 0 || (total == 0) != (fields.Count == 0)) throw new ArgumentException("Invalid asteroid population count.");
        var count = 0L;
        var ids = new HashSet<int>();
        foreach (var field in fields)
        {
            if (field == null || field.FieldId <= 0 || !ids.Add(field.FieldId) || !field.Center.IsFinite() ||
                field.PresetIndex < 0 || field.PresetIndex >= catalogue.Fields.Count || field.InstanceCount < 1 ||
                !float.IsFinite(field.Radius) || field.Radius <= 0 || field.SystemId < -1)
                throw new ArgumentException("Invalid or duplicate asteroid field.");
            var definition = catalogue.Fields[field.PresetIndex];
            var minimum = (long)definition.AsteroidCount.Min * catalogue.Generation.Layers;
            var maximum = (long)definition.AsteroidCount.Max * catalogue.Generation.Layers;
            if (field.InstanceCount < minimum || field.InstanceCount > maximum)
                throw new ArgumentException($"Asteroid field {field.FieldId} has {field.InstanceCount} instances; expected {minimum}..{maximum} from asteroid_fields.yml AsteroidCount * Generation.Layers.");
            if (field.InstanceCount > GameConfigSystem.GameConfig.AsteroidMaxInstancesPerField)
                throw new ArgumentException($"Asteroid field {field.FieldId} has {field.InstanceCount} instances; exceeds [asteroids] max_instances_per_field ({GameConfigSystem.GameConfig.AsteroidMaxInstancesPerField}) in config.cfg.");
            count += field.InstanceCount;
        }
        if (count != total) throw new ArgumentException("Asteroid field counts do not match the population.");
    }

    internal static void ValidateInstance(AsteroidCatalogue catalogue, IReadOnlyList<AsteroidFieldRecord> fields,
        AsteroidInstanceRecord row)
    {
        if (row == null || row.InstanceId <= 0 || row.InstanceId == long.MaxValue || !row.Position.IsFinite() ||
            !float.IsFinite(row.Rotation) || row.AppearanceIndex < 0 || row.AppearanceIndex >= catalogue.Appearances.Count)
            throw new ArgumentException("Invalid asteroid instance identity, appearance or transform.");
        AsteroidFieldRecord? field = null;
        foreach (var candidate in fields) if (candidate.FieldId == row.FieldId) { field = candidate; break; }
        if (field == null) throw new ArgumentException("Asteroid instance references an unknown field.");
        var appearance = catalogue.Appearances[row.AppearanceIndex];
        var preset = catalogue.Fields[field.PresetIndex];
        var eligible = false;
        foreach (var member in preset.Families)
            foreach (var index in catalogue.Families[member.FamilyIndex].AppearanceIndices)
                if (index == row.AppearanceIndex) { eligible = true; break; }
        if (eligible)
        {
            var footprint = AsteroidFootprintGeometry.RotatedCells(appearance, row.Rotation);
            if (!AsteroidFootprintGeometry.InsideDisc(footprint, row.Position, field.Center, field.Radius))
                throw new ArgumentException("Asteroid footprint exceeds its field envelope.");
            return;
        }
        throw new ArgumentException("Asteroid instance references an incompatible family.");
    }
}
