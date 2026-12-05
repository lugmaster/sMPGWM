using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.UniverseSystem;
namespace sMPGWM.Scripts.AsteroidSystem;

public static class AsteroidResidencyDemand
{
    // Bound loading-time bookkeeping for invalid/extreme authored envelopes.
    private const int MaximumCandidateRegions = 1000000;

    public static AsteroidResidencyDemandEstimate Estimate(IReadOnlyList<AsteroidFieldRecord> fields,
        int observers, int ringRadius = UniverseStreamingConfig.ResidentRadius)
    {
        if (observers < 1 || ringRadius is < 0 or > UniverseStreamingConfig.CacheRadius)
            throw new ArgumentOutOfRangeException(nameof(observers));
        var regions = new Dictionary<Vector2I, List<int>>();
        var total = 0;
        for (var index = 0; index < fields.Count; index++)
        {
            var field = fields[index];
            if (!float.IsFinite(field.Radius) || field.Radius <= 0 || field.InstanceCount < 1)
                throw new ArgumentException($"Invalid field envelope/count for residency sizing: {field.FieldId}.");
            total = checked(total + field.InstanceCount);
            var extent = Vector2.One * field.Radius;
            var first = UniverseChunkCoordinator.ChunkAt(field.Center - extent) - Vector2I.One * ringRadius;
            var last = UniverseChunkCoordinator.ChunkAt(field.Center + extent) + Vector2I.One * ringRadius;
            var area = ((long)last.X - first.X + 1) * ((long)last.Y - first.Y + 1);
            if (area > MaximumCandidateRegions)
                throw new InvalidOperationException($"Field {field.FieldId} spans too many residency regions: {area}.");
            for (var y = first.Y; y <= last.Y; y++)
            for (var x = first.X; x <= last.X; x++)
            {
                var key = new Vector2I(x, y);
                if (!regions.TryGetValue(key, out var members))
                {
                    if (regions.Count >= MaximumCandidateRegions) throw new InvalidOperationException("Asteroid residency sizing exceeded its region safety limit.");
                    regions.Add(key, members = new List<int>());
                }
                members.Add(index);
            }
        }
        var candidates = new Region[regions.Count];
        var next = 0;
        foreach (var pair in regions)
        {
            var bodies = 0;
            foreach (var index in pair.Value) bodies = checked(bodies + fields[index].InstanceCount);
            candidates[next++] = new Region(pair.Key, pair.Value, bodies);
        }
        Array.Sort(candidates, static (a, b) => a.Bodies != b.Bodies ? b.Bodies.CompareTo(a.Bodies)
            : a.Center.Y != b.Center.Y ? a.Center.Y.CompareTo(b.Center.Y) : a.Center.X.CompareTo(b.Center.X));
        long upper = 0;
        for (var i = 0; i < Math.Min(observers, candidates.Length); i++) upper += candidates[i].Bodies;
        var selected = new bool[fields.Count];
        var centers = new List<Vector2I>(Math.Min(observers, candidates.Length));
        var greedy = 0;
        for (var observer = 0; observer < observers; observer++)
        {
            Region? best = null;
            var bestGain = 0;
            foreach (var candidate in candidates)
            {
                var gain = 0;
                foreach (var index in candidate.Members) if (!selected[index]) gain += fields[index].InstanceCount;
                if (gain <= bestGain) continue;
                bestGain = gain;
                best = candidate;
            }
            if (best == null) break;
            centers.Add(best.Center);
            greedy += bestGain;
            foreach (var index in best.Members) selected[index] = true;
        }
        return new AsteroidResidencyDemandEstimate(total, candidates.Length == 0 ? 0 : candidates[0].Bodies,
            (int)Math.Min(total, upper), greedy, centers.ToArray(), candidates.Length);
    }

    private sealed class Region(Vector2I center, List<int> members, int bodies)
    {
        internal readonly Vector2I Center = center;
        internal readonly List<int> Members = members;
        internal readonly int Bodies = bodies;
    }
}
