using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.UniverseSystem;
namespace sMPGWM.Scripts.AsteroidSystem;
public static class AsteroidFieldGenerator
{
    public const string Algorithm = "fields-v4;fixed-layout;overlapping-layers;warped-value-noise-arms;enclosing-disc";

    public static async Task<AsteroidFieldLayout> GenerateUniverseAsync(AsteroidCatalogue catalogue,
        UniverseManifest universe, IReadOnlyList<AsteroidFieldExclusion> reservations,
        long memoryLimitBytes, Func<Task> yieldToFrame, CancellationToken cancellation = default,
        IAsteroidFieldPlacement? placement = null, Action<int, int>? progress = null, int frequency = 1, Action<string, string>? status = null)
    {
        if (memoryLimitBytes <= 0) throw new ArgumentException("Invalid layout memory limit.");
        var seed = unchecked((ulong)universe.Seed);
        var settings = catalogue.Generation;
        var multiplier = frequency switch { 0 => settings.FewFrequency, 1 => settings.NormalFrequency, 2 => settings.ManyFrequency, _ => throw new ArgumentOutOfRangeException(nameof(frequency)) };
        status?.Invoke("Asteroid fields: determining field counts", "");
        var requests = new List<(int Preset, UniverseSystemDefinition? System)>();
        foreach (var system in universe.Systems)
        {
            var random = new AsteroidRandom(AsteroidSeed.Derive(seed, system.Id, 0, 1));
            var count = (int)Math.Round(random.Range(settings.SystemFieldCount) * multiplier, MidpointRounding.AwayFromZero);
            for (var i = 0; i < count; i++) requests.Add((0, system));
        }
        var openCount = (int)Math.Ceiling(universe.Systems.Length * settings.OpenSpaceFieldsPerSystem * multiplier);
        for (var i = 0; i < openCount; i++) requests.Add((1, null));
        var exclusions = new List<AsteroidFieldExclusion>(reservations);
        exclusions.Add(new AsteroidFieldExclusion(universe.SpawnPosition, (float)settings.SpawnClearance, "spawn"));
        foreach (var body in universe.Bodies)
            exclusions.Add(new AsteroidFieldExclusion(body.Position, CelestialFootprint.Radius(body, universe.ParallaxFactor) + (float)settings.CelestialMargin, $"celestial {body.Id}"));
        var fields = new AsteroidFieldRecord[requests.Count];
        progress?.Invoke(0, fields.Length);
        var arrangements = new AsteroidFieldArrangement[fields.Length];
        var initial = new List<AsteroidInstanceRecord>();
        var nextId = 1L;
        long bytes = 0;
        placement ??= new WarpedAsteroidFieldPlacement();
        for (var f = 0; f < fields.Length; f++)
        {
            cancellation.ThrowIfCancellationRequested();
            var fieldId = f + 1;
            var request = requests[f];
            var definition = catalogue.Fields[request.Preset];
            var count = new AsteroidRandom(AsteroidSeed.Derive(seed, fieldId, 0, 2)).Range(definition.AsteroidCount) * settings.Layers;
            if (count > GameConfigSystem.GameConfig.AsteroidMaxInstancesPerField)
                throw new InvalidOperationException($"Asteroid field {fieldId} requires {count} instances; exceeds [asteroids] max_instances_per_field ({GameConfigSystem.GameConfig.AsteroidMaxInstancesPerField}) in config.cfg.");
            bytes = checked(bytes + (long)count * 64);
            if (bytes > memoryLimitBytes) throw new InvalidOperationException($"Asteroid layout memory budget exceeded: seed={seed}, field={fieldId}, required={bytes}, limit={memoryLimitBytes}.");
            status?.Invoke("Asteroid fields: generating populations", $"{f + 1}/{fields.Length}");
            var planned = Compose(catalogue, definition, count, AsteroidSeed.Derive(seed, fieldId, 0, 4));
            var area = 0d;
            foreach (var instance in planned) area += instance.Footprint.Length / 4 * 4096;
            var extent = (float)(Math.Sqrt(area / settings.Layers / (Math.PI * definition.Coverage)) * definition.ExtentScale);
            status?.Invoke("Asteroid fields: placing individual asteroids", $"{f + 1}/{fields.Length}");
            var positions = await placement.PlaceAsync(planned, extent, AsteroidSeed.Derive(seed, fieldId, 0, 3), settings, yieldToFrame, cancellation);
            if (positions.Length != count) throw new InvalidOperationException($"Placement returned the wrong count: seed={seed}, field={fieldId}.");
            status?.Invoke("Asteroid fields: enclosing field", $"{f + 1}/{fields.Length}");
            var reach = 0d;
            for (var slot = 0; slot < count; slot++)
            {
                var position = positions[slot];
                if (!position.IsFinite()) throw new InvalidOperationException($"Placement returned an invalid position: seed={seed}, field={fieldId}, slot={slot}.");
                reach = Math.Max(reach, Math.Sqrt((double)position.X * position.X + (double)position.Y * position.Y) + planned[slot].Radius);
            }
            // Cover rounding when local positions are translated into universe coordinates.
            var bound = Math.Max(universe.Bounds.X, universe.Bounds.Y);
            var radius = MathF.BitIncrement((float)reach + 2 * (MathF.BitIncrement(bound) - bound));
            if (!float.IsFinite(radius)) throw new InvalidOperationException($"Placement returned an invalid extent: seed={seed}, field={fieldId}.");
            status?.Invoke("Asteroid fields: placing field boundaries", $"{f + 1}/{fields.Length}");
            var center = Distribute(fieldId, radius, request.System, universe, fields, f, exclusions, settings, seed);
            fields[f] = new AsteroidFieldRecord(fieldId, request.Preset, center, count) { Radius = radius, SystemId = request.System?.Id ?? -1 };
            var records = new AsteroidInstanceRecord[count];
            for (var slot = 0; slot < count; slot++)
            {
                var item = planned[slot];
                records[slot] = new AsteroidInstanceRecord(nextId + slot, fieldId, item.AppearanceIndex, center + positions[slot], item.Rotation);
            }
            progress?.Invoke(f + 1, fields.Length);
            arrangements[f] = new AsteroidFieldArrangement(fieldId, records);
            initial.AddRange(records);
            nextId += count;
            await yieldToFrame();
        }
        cancellation.ThrowIfCancellationRequested();
        status?.Invoke("Asteroid fields: layouts ready", $"{fields.Length} fields, {initial.Count} initial asteroids");
        return new AsteroidFieldLayout(seed, nextId, fields, initial.ToArray(), arrangements);
    }

    private static AsteroidPlannedInstance[] Compose(AsteroidCatalogue catalogue, AsteroidFieldDefinition definition, int count, ulong seed)
    {
        var random = new AsteroidRandom(seed);
        var result = new AsteroidPlannedInstance[count];
        for (var slot = 0; slot < count; slot++)
        {
            var family = catalogue.Families[definition.Families[random.Integer(definition.Families.Count)].FamilyIndex];
            var appearance = family.AppearanceIndices[random.Integer(family.AppearanceIndices.Count)];
            var rotation = Math.Min((float)(random.Unit() * Math.Tau), MathF.BitDecrement((float)Math.Tau));
            var footprint = AsteroidFootprintGeometry.RotatedCells(catalogue.Appearances[appearance], rotation);
            var reach = 0f;
            foreach (var point in footprint) reach = Math.Max(reach, point.Length());
            result[slot] = new AsteroidPlannedInstance(appearance, rotation, footprint, reach);
        }
        return result;
    }

    private static Vector2 Distribute(int fieldId, float radius, UniverseSystemDefinition? system,
        UniverseManifest universe, AsteroidFieldRecord[] fields, int existing, List<AsteroidFieldExclusion> exclusions,
        AsteroidGenerationDefinition settings, ulong seed)
    {
        var random = new AsteroidRandom(AsteroidSeed.Derive(seed, fieldId, 0, 1));
        var reason = "bounds";
        for (var attempt = 0; attempt < settings.DistributionAttempts; attempt++)
        {
            Vector2 center;
            if (system != null)
            {
                if (system.Radius <= radius) { reason = "system envelope too small"; break; }
                var r = Math.Sqrt(random.Unit()) * (system.Radius - radius);
                var angle = random.Unit() * Math.Tau;
                center = system.Position + new Vector2((float)(r * Math.Cos(angle)), (float)(r * Math.Sin(angle)));
            }
            else center = new Vector2((float)(random.Unit() * universe.Bounds.X), (float)(random.Unit() * universe.Bounds.Y));
            var border = radius + settings.WorldBorderMargin;
            if (center.X < border || center.Y < border || center.X > universe.Bounds.X - border || center.Y > universe.Bounds.Y - border) continue;
            var clear = true;
            if (system == null)
                foreach (var other in universe.Systems)
                    if (Overlaps(center, radius, other.Position, other.Radius)) { reason = $"system {other.Id}"; clear = false; break; }
            if (!clear) continue;
            foreach (var exclusion in exclusions)
                if (Overlaps(center, radius, exclusion.Center, exclusion.Radius)) { reason = exclusion.Reason; clear = false; break; }
            if (!clear) continue;
            for (var i = 0; i < existing; i++)
                if (Overlaps(center, radius + settings.FieldSeparation, fields[i].Center, fields[i].Radius)) { reason = $"field {fields[i].FieldId}"; clear = false; break; }
            if (clear) return center;
        }
        throw new InvalidOperationException($"Asteroid distribution failed: seed={seed}, field={fieldId}, system={system?.Id ?? -1}, radius={radius}, exclusion={reason}, attempts={settings.DistributionAttempts}.");
    }

    private static bool Overlaps(Vector2 a, double ar, Vector2 b, double br)
    {
        var dx = (double)a.X - b.X; var dy = (double)a.Y - b.Y;
        return dx * dx + dy * dy <= (ar + br) * (ar + br);
    }
}
