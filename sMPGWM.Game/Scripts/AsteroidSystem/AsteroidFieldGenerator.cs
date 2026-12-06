using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.UniverseSystem;
namespace sMPGWM.Scripts.AsteroidSystem;
public static class AsteroidFieldGenerator
{
    public const string Algorithm = "fields-v3;two-overlapping-layers;splitmix64-identity-streams;warped-value-noise-arms;disc-clearance";

    public static async Task<AsteroidFieldLayout> GenerateUniverseAsync(AsteroidCatalogue catalogue,
        UniverseManifest universe, IReadOnlyList<AsteroidFieldExclusion> reservations, int variantCount,
        long memoryLimitBytes, Func<Task> yieldToFrame, CancellationToken cancellation = default,
        IAsteroidFieldPlacement? placement = null, Action<int, int>? progress = null, int frequency = 1, Action<string, string>? status = null)
    {
        if (variantCount is < 2 or > 32 || memoryLimitBytes <= 0) throw new ArgumentException("Invalid arrangement bank limits.");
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
        progress?.Invoke(0, fields.Length * variantCount);
        var banks = new AsteroidFieldArrangementBank[fields.Length];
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
            bytes = checked(bytes + (long)count * variantCount * 64);
            if (bytes > memoryLimitBytes) throw new InvalidOperationException($"Asteroid arrangement memory budget exceeded: seed={seed}, field={fieldId}, required={bytes}, limit={memoryLimitBytes}.");
            status?.Invoke("Asteroid fields: generating arrangement populations", $"Field {f + 1}/{fields.Length}, {variantCount} arrangements, {count} asteroids each");
            var planned = new AsteroidPlannedInstance[variantCount][];
            var maxArea = 0d;
            var maxReach = 0f;
            for (var variant = 0; variant < variantCount; variant++)
            {
                planned[variant] = Compose(catalogue, definition, count, AsteroidSeed.Derive(seed, fieldId, variant, 4));
                var area = 0d;
                foreach (var instance in planned[variant])
                {
                    area += instance.Footprint.Length / 4 * 4096;
                    maxReach = Math.Max(maxReach, instance.Radius);
                }
                maxArea = Math.Max(maxArea, area);
            }
            var radius = (float)(Math.Sqrt(maxArea / settings.Layers / (Math.PI * definition.Coverage)) * definition.ExtentScale + maxReach);
            status?.Invoke("Asteroid fields: placing field boundaries", $"Field {f + 1}/{fields.Length}");
            var center = Distribute(fieldId, radius, request.System, universe, fields, f, exclusions, settings, seed);
            fields[f] = new AsteroidFieldRecord(fieldId, request.Preset, center, count) { Radius = radius, SystemId = request.System?.Id ?? -1 };
            var variants = new AsteroidInstanceRecord[variantCount][];
            for (var variant = 0; variant < variantCount; variant++)
            {
                status?.Invoke("Asteroid fields: placing individual asteroids", $"Field {f + 1}/{fields.Length}, arrangement {variant + 1}/{variantCount}, {count} asteroids");
                var positions = await placement.PlaceAsync(planned[variant], radius, AsteroidSeed.Derive(seed, fieldId, variant, 3), settings, yieldToFrame, cancellation);
                if (positions.Length != count) throw new InvalidOperationException($"Placement returned the wrong count: seed={seed}, field={fieldId}, variant={variant}.");
                variants[variant] = new AsteroidInstanceRecord[count];
                for (var slot = 0; slot < count; slot++)
                {
                    var item = planned[variant][slot];
                    if (!positions[slot].IsFinite() || !AsteroidFootprintGeometry.InsideDisc(item.Footprint, positions[slot], Vector2.Zero, radius))
                        throw new InvalidOperationException($"Placement escaped its envelope: seed={seed}, field={fieldId}, variant={variant}, slot={slot}.");
                    variants[variant][slot] = new AsteroidInstanceRecord(nextId + slot, fieldId, item.AppearanceIndex, center + positions[slot], item.Rotation);
                }
            }
            progress?.Invoke((f + 1) * variantCount, fields.Length * variantCount);
            banks[f] = new AsteroidFieldArrangementBank(fieldId, variants, seed);
            initial.AddRange(variants[0]);
            nextId += count;
            await yieldToFrame();
        }
        cancellation.ThrowIfCancellationRequested();
        status?.Invoke("Asteroid fields: arrangement banks ready", $"{fields.Length} fields, {initial.Count} initial asteroids");
        return new AsteroidFieldLayout(seed, nextId, fields, initial.ToArray(), banks);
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
