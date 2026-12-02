using System;
using Godot;
using sMPGWM.Scripts.ParallaxSystem;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed class CelestialStreamingDemand
{
    public const byte VisiblePriority = 0;
    public const byte ResidentPriority = 1;
    public const byte CameraCachePriority = 2;
    public const byte ChunkCachePriority = 3;
    public const byte NoPriority = byte.MaxValue;

    private readonly UniverseBody[] _bodies;
    private readonly float _factor;
    private readonly ProjectedCelestialIndex _index;
    private readonly UniverseChunkCoordinator _chunks = new();
    private readonly int[] _query;
    private readonly int[] _requested;
    private readonly int[] _chunkCandidates;
    private readonly bool[] _chunkWanted;
    private readonly byte[] _priorities;
    private int _count, _chunkCount;
    private Rect2 _previousBounds;
    private bool _initialized;

    public ReadOnlySpan<int> Requested => _requested.AsSpan(0, _count);
    public int ResidentCount { get; private set; }
    public byte Priority(int index) => _priorities[index];
    public bool Wants(int index) => _priorities[index] != NoPriority;

    public CelestialStreamingDemand(UniverseBody[] bodies, float factor)
    {
        _bodies = bodies;
        _factor = factor;
        _index = new ProjectedCelestialIndex(bodies, factor);
        _query = new int[bodies.Length];
        _requested = new int[bodies.Length];
        _chunkCandidates = new int[bodies.Length];
        _chunkWanted = new bool[bodies.Length];
        _priorities = new byte[bodies.Length];
        Array.Fill(_priorities, NoPriority);
    }

    public void Update(Vector2 cameraPosition, Rect2 projectedBounds)
    {
        Span<Vector2> positions = stackalloc Vector2[1];
        positions[0] = cameraPosition;
        var chunksChanged = _chunks.Update(positions);
        if (_initialized && !chunksChanged && projectedBounds == _previousBounds) return;
        if (chunksChanged) UpdateChunkCandidates();
        for (var i = 0; i < _count; i++) _priorities[_requested[i]] = NoPriority;
        _count = 0;
        for (var i = 0; i < _chunkCount; i++) Request(_chunkCandidates[i], ChunkCachePriority);
        var count = _index.Query(projectedBounds.Grow(SpaceLayerOrder.CelestialCacheMargin), _query);
        for (var i = 0; i < count; i++) Request(_query[i], CameraCachePriority);
        ResidentCount = _index.Query(projectedBounds.Grow(SpaceLayerOrder.CelestialResidentMargin), _query);
        for (var i = 0; i < ResidentCount; i++) Request(_query[i], ResidentPriority);
        _previousBounds = projectedBounds;
        _initialized = true;
    }

    private void UpdateChunkCandidates()
    {
        for (var i = 0; i < _chunkCount; i++) _chunkWanted[_chunkCandidates[i]] = false;
        _chunkCount = 0;
        var margin = SpaceLayerOrder.CelestialCacheMargin / _factor;
        foreach (var chunk in _chunks.CachedChunks)
        {
            var bounds = new Rect2((Vector2)chunk * UniverseStreamingConfig.ChunkSize,
                Vector2.One * UniverseStreamingConfig.ChunkSize);
            var projected = new Rect2(bounds.Position * _factor, bounds.Size * _factor)
                .Grow(SpaceLayerOrder.CelestialCacheMargin);
            var count = _index.Query(projected, _query);
            for (var i = 0; i < count; i++)
            {
                var id = _query[i];
                if (_chunkWanted[id] || !CelestialFootprint.Intersects(_bodies[id], _factor, bounds, margin)) continue;
                _chunkWanted[id] = true;
                _chunkCandidates[_chunkCount++] = id;
            }
        }
    }

    private void Request(int index, byte priority)
    {
        if (_priorities[index] == NoPriority) _requested[_count++] = index;
        _priorities[index] = Math.Min(_priorities[index], priority);
    }
}
