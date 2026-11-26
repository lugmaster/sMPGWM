using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed class UniverseSpatialIndex
{
    private readonly Dictionary<Vector2I, int[]> _bodies = new();
    private readonly int[] _marks;
    private int _query;

    public UniverseSpatialIndex(UniverseBody[] bodies)
    {
        ArgumentNullException.ThrowIfNull(bodies);
        _marks = new int[bodies.Length];
        var entries = new Dictionary<Vector2I, List<int>>();
        for (var i = 0; i < bodies.Length; i++)
        {
            var body = bodies[i];
            var radius = body.Radius + CelestialProjection.MaximumDisplacement;
            var min = UniverseChunkCoordinator.ChunkAt(body.Position - Vector2.One * radius);
            var max = UniverseChunkCoordinator.ChunkAt(body.Position + Vector2.One * radius);
            for (var y = min.Y; y <= max.Y; y++)
            for (var x = min.X; x <= max.X; x++)
            {
                var coordinate = new Vector2I(x, y);
                if (!entries.TryGetValue(coordinate, out var list)) entries.Add(coordinate, list = new List<int>());
                list.Add(i);
            }
        }
        foreach (var pair in entries) _bodies.Add(pair.Key, pair.Value.ToArray());
    }

    public int QueryNeighborhood(Vector2I center, int radius, Span<int> results)
    {
        if (radius < 0 || radius > UniverseStreamingConfig.CacheRadius) throw new ArgumentOutOfRangeException(nameof(radius));
        if (results.Length < _marks.Length) throw new ArgumentException("Provide capacity for every body.", nameof(results));
        if (_query == int.MaxValue) { Array.Clear(_marks); _query = 0; }
        _query++;
        var count = 0;
        for (var y = -radius; y <= radius; y++)
        for (var x = -radius; x <= radius; x++)
        {
            if (!_bodies.TryGetValue(center + new Vector2I(x, y), out var ids)) continue;
            foreach (var id in ids)
            {
                if (_marks[id] == _query) continue;
                _marks[id] = _query;
                results[count++] = id;
            }
        }
        return count;
    }
}
