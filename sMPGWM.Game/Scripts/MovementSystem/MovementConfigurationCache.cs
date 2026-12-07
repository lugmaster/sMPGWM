using System;
using System.Collections.Generic;
using sMPGWM.Scripts.NetworkSystem;

namespace sMPGWM.Scripts.MovementSystem;

public sealed class MovementConfigurationCache
{
    private readonly Dictionary<string, MovementConfigurationState> _states = new(WorldTopology.MaxEntities, StringComparer.Ordinal);
    private readonly string?[] _removed = new string?[WorldTopology.MaxEntities];

    public bool TryResolve(string entity, long revision, out MovementConfiguration configuration)
    {
        if (_states.TryGetValue(entity, out var state) && state.Revision == revision)
        {
            configuration = state.Configuration;
            return true;
        }
        configuration = default;
        return false;
    }

    public bool Remember(MovementConfigurationState state)
    {
        if (_states.TryGetValue(state.Entity, out var previous))
        {
            if (state.Revision < previous.Revision) return true;
            if (state.Revision == previous.Revision) return state.Configuration == previous.Configuration;
        }
        else if (_states.Count == WorldTopology.MaxEntities) return false;
        _states[state.Entity] = state;
        return true;
    }

    public void Prune(Func<string, bool> exists)
    {
        var count = 0;
        foreach (var entity in _states.Keys)
            if (!exists(entity)) _removed[count++] = entity;
        for (var i = 0; i < count; i++)
        {
            _states.Remove(_removed[i]!);
            _removed[i] = null;
        }
    }

    public void Clear() => _states.Clear();
}
