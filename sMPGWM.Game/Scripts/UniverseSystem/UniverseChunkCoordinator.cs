using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.UniverseSystem;

public sealed class UniverseChunkCoordinator
{
    private static readonly ContextLogger Log = new(nameof(UniverseChunkCoordinator));

    private readonly HashSet<Vector2I> _active = new(10);
    private readonly HashSet<Vector2I> _resident = new(90);
    private readonly HashSet<Vector2I> _cached = new(250);
    private readonly Vector2I[] _previous = new Vector2I[UniverseStreamingConfig.MaximumPlayers];
    private int _count = -1;

    public IReadOnlySet<Vector2I> ActiveChunks => _active;
    public IReadOnlySet<Vector2I> ResidentChunks => _resident;
    public IReadOnlySet<Vector2I> CachedChunks => _cached;

    public static Vector2I ChunkAt(Vector2 position)
    {
        if (!position.IsFinite() || Math.Abs((double)position.X) > (int.MaxValue - 4d) * UniverseStreamingConfig.ChunkSize ||
            Math.Abs((double)position.Y) > (int.MaxValue - 4d) * UniverseStreamingConfig.ChunkSize)
            throw new ArgumentOutOfRangeException(nameof(position));
        return new Vector2I((int)Math.Floor(position.X / (double)UniverseStreamingConfig.ChunkSize),
            (int)Math.Floor(position.Y / (double)UniverseStreamingConfig.ChunkSize));
    }

    public bool Update(ReadOnlySpan<Vector2> positions)
    {
        if (positions.Length > _previous.Length) throw new ArgumentOutOfRangeException(nameof(positions));
        Span<Vector2I> pending = stackalloc Vector2I[UniverseStreamingConfig.MaximumPlayers];
        var changed = _count != positions.Length;
        for (var i = 0; i < positions.Length; i++)
        {
            var chunk = ChunkAt(positions[i]);
            changed |= _previous[i] != chunk;
            pending[i] = chunk;
        }
        if (!changed) return false;
        pending[..positions.Length].CopyTo(_previous);
        _count = positions.Length;
        _active.Clear();
        _resident.Clear();
        _cached.Clear();
        for (var i = 0; i < _count; i++)
        {
            var center = _previous[i];
            _active.Add(center);
            for (var y = -UniverseStreamingConfig.CacheRadius; y <= UniverseStreamingConfig.CacheRadius; y++)
            for (var x = -UniverseStreamingConfig.CacheRadius; x <= UniverseStreamingConfig.CacheRadius; x++)
            {
                var chunk = center + new Vector2I(x, y);
                _cached.Add(chunk);
                if (Math.Abs(x) <= UniverseStreamingConfig.ResidentRadius && Math.Abs(y) <= UniverseStreamingConfig.ResidentRadius)
                    _resident.Add(chunk);
            }
        }
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Streaming demand changed: players={_count}, active={_active.Count}, resident={_resident.Count}, cached={_cached.Count}.");
        return true;
    }
}
