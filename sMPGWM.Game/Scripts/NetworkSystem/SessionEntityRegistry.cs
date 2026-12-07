using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class SessionEntityRegistry
{
    private readonly Dictionary<string, int> _indices = new(WorldTopology.MaxEntities, StringComparer.Ordinal);
    private readonly Dictionary<int, string> _names = new(WorldTopology.MaxEntities);
    private int _nextIndex;

    internal Dictionary<string, int>.KeyCollection Names => _indices.Keys;
    internal int Find(string entity) => _indices.GetValueOrDefault(entity);
    internal string? Resolve(int index) => _names.GetValueOrDefault(index);

    internal int GetOrAdd(string entity)
    {
        if (_indices.TryGetValue(entity, out var index)) return index;
        index = checked(_nextIndex + 1);
        Register(index, entity);
        return index;
    }

    internal void Register(int index, string entity)
    {
        if (index <= 0 || _names.ContainsKey(index) || _indices.ContainsKey(entity))
            throw new ArgumentException("Duplicate or invalid session entity index.");
        _indices.Add(entity, index);
        _names.Add(index, entity);
        _nextIndex = Math.Max(_nextIndex, index);
    }

    internal void Remove(string entity)
    {
        if (_indices.Remove(entity, out var index)) _names.Remove(index);
    }

    internal void Clear()
    {
        _indices.Clear();
        _names.Clear();
        _nextIndex = 0;
    }
}
