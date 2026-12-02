using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed class ProjectedCelestialIndex
{
    private const int CellSize = 4096;
    private const int MaximumCellsPerBody = 64;
    private readonly Dictionary<Vector2I, int[]> _cells = new();
    private readonly Rect2[] _bounds;
    private readonly int[] _unindexed;
    private readonly int[] _marks;
    private int _query;

    public ProjectedCelestialIndex(UniverseBody[] bodies, float factor)
        : this(ProjectBounds(bodies, factor)) { }

    public ProjectedCelestialIndex(ReadOnlySpan<Rect2> bounds)
    {
        _bounds = bounds.ToArray();
        _marks = new int[_bounds.Length];
        var entries = new Dictionary<Vector2I, List<int>>();
        var unindexed = new List<int>();
        for (var i = 0; i < _bounds.Length; i++)
        {
            var rectangle = _bounds[i];
            if (!rectangle.IsFinite() || !rectangle.End.IsFinite() || rectangle.Size.X < 0 || rectangle.Size.Y < 0)
                throw new ArgumentException("Bounds must be finite and nonnegative.", nameof(bounds));
            if (!TryCells(rectangle, out var min, out var max) || CellCount(min, max) > MaximumCellsPerBody)
            {
                unindexed.Add(i);
                continue;
            }
            for (var y = min.Y; y <= max.Y; y++)
            for (var x = min.X; x <= max.X; x++)
            {
                var cell = new Vector2I(x, y);
                if (!entries.TryGetValue(cell, out var ids)) entries.Add(cell, ids = new List<int>());
                ids.Add(i);
            }
        }
        foreach (var entry in entries) _cells.Add(entry.Key, entry.Value.ToArray());
        _unindexed = unindexed.ToArray();
    }

    private static Rect2[] ProjectBounds(UniverseBody[] bodies, float factor)
    {
        ArgumentNullException.ThrowIfNull(bodies);
        if (!float.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        var result = new Rect2[bodies.Length];
        for (var i = 0; i < bodies.Length; i++)
        {
            var radius = Vector2.One * bodies[i].Radius;
            result[i] = new Rect2(bodies[i].Position * factor - radius, radius * 2);
        }
        return result;
    }

    public int Query(Rect2 projectedBounds, Span<int> results)
    {
        if (results.Length < _bounds.Length) throw new ArgumentException("Provide capacity for every body.", nameof(results));
        if (!projectedBounds.IsFinite() || !projectedBounds.End.IsFinite() || projectedBounds.Size.X < 0 || projectedBounds.Size.Y < 0)
            throw new ArgumentOutOfRangeException(nameof(projectedBounds));
        var count = 0;
        // Wide views and coordinates beyond grid range still have bounded work.
        if (!TryCells(projectedBounds, out var min, out var max) || CellCount(min, max) > _cells.Count)
        {
            for (var i = 0; i < _bounds.Length; i++)
                if (_bounds[i].Intersects(projectedBounds, true)) results[count++] = i;
            return count;
        }
        if (_query == int.MaxValue) { Array.Clear(_marks); _query = 0; }
        _query++;
        for (var y = min.Y; y <= max.Y; y++)
        for (var x = min.X; x <= max.X; x++)
        {
            if (!_cells.TryGetValue(new Vector2I(x, y), out var ids)) continue;
            foreach (var id in ids)
            {
                if (_marks[id] == _query) continue;
                _marks[id] = _query;
                if (_bounds[id].Intersects(projectedBounds, true)) results[count++] = id;
            }
        }
        foreach (var id in _unindexed)
            if (_bounds[id].Intersects(projectedBounds, true)) results[count++] = id;
        return count;
    }

    private static double CellCount(Vector2I min, Vector2I max)
        => ((double)max.X - min.X + 1) * ((double)max.Y - min.Y + 1);

    private static bool TryCells(Rect2 bounds, out Vector2I min, out Vector2I max)
    {
        var left = Math.Floor((double)bounds.Position.X / CellSize);
        var top = Math.Floor((double)bounds.Position.Y / CellSize);
        var right = Math.Floor((double)bounds.End.X / CellSize);
        var bottom = Math.Floor((double)bounds.End.Y / CellSize);
        min = default;
        max = default;
        if (left < int.MinValue || top < int.MinValue || right >= int.MaxValue || bottom >= int.MaxValue) return false;
        min = new Vector2I((int)left, (int)top);
        max = new Vector2I((int)right, (int)bottom);
        return true;
    }
}
