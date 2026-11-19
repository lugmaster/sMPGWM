using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed class ShipEffectState
{
    private readonly List<BehaviourInstance> _instances = new(ShipRuntime.MaxBehaviours);
    private readonly List<SupportedBehaviour?> _definitions = new(ShipRuntime.MaxBehaviours);
    private readonly List<string> _grantedConditions = new(ShipRuntime.MaxConditions);
    private readonly StatsController _stats;
    public IReadOnlyList<BehaviourInstance> Active { get; }
    internal ShipEffectState(StatsController stats) { _stats = stats; Active = _instances.AsReadOnly(); }
    internal bool Apply(SupportedBehaviour definition, long tick, long identity, out bool created)
    {
        if (tick < 0 || identity <= 0) throw new ArgumentOutOfRangeException(nameof(tick));
        var deadline = checked(tick + definition.DurationTicks);
        created = false;
        for (var i = 0; i < _instances.Count; i++)
        {
            var active = _instances[i];
            if (active.DefinitionId != definition.Definition.Id) continue;
            _instances[i] = active with { Deadline = deadline };
            return true;
        }
        if (_instances.Count >= ShipRuntime.MaxBehaviours) return false;
        _stats.SetSource(new(StatContributionKind.Effect, identity), definition.Modifiers);
        _instances.Add(new(definition.Definition.Id, identity, deadline));
        _definitions.Add(definition);
        created = true;
        return true;
    }
    private void Remove(int index)
    {
        _stats.RemoveSource(new(StatContributionKind.Effect, _instances[index].RuntimeId));
        _instances.RemoveAt(index);
        _definitions.RemoveAt(index);
    }
    internal bool Expire(long tick)
    {
        var changed = false;
        for (var i = _instances.Count - 1; i >= 0; i--)
        {
            if (tick < _instances[i].Deadline) continue;
            Remove(i);
            changed = true;
        }
        return changed;
    }
    internal bool RemoveBlocked(IReadOnlyList<string> conditions)
    {
        var changed = false;
        for (var i = _instances.Count - 1; i >= 0; i--)
        {
            if (_definitions[i]?.Definition is not { } definition) continue;
            var blocked = false;
            foreach (var blocker in definition.BlockedByConditions)
                for (var j = 0; j < conditions.Count; j++)
                    if (conditions[j] == blocker) blocked = true;
            if (!blocked) continue;
            Remove(i);
            changed = true;
        }
        return changed;
    }
    internal void SynchronizeConditions(List<string> conditions)
    {
        foreach (var condition in _grantedConditions) conditions.Remove(condition);
        _grantedConditions.Clear();
        foreach (var prepared in _definitions)
        {
            if (prepared == null) continue;
            foreach (var condition in prepared.Definition.GrantedConditions)
            {
                if (!_grantedConditions.Contains(condition)) _grantedConditions.Add(condition);
                if (!conditions.Contains(condition)) conditions.Add(condition);
            }
        }
    }
    internal bool ProtectFromLethalDamage(double capacity, out double health)
    {
        for (var i = 0; i < _instances.Count; i++)
        {
            if (_definitions[i]?.Definition.LethalProtection is not { } protection) continue;
            health = capacity * protection.HealthFraction;
            if (protection.ConsumeOnSuccess) Remove(i);
            return true;
        }
        health = 0;
        return false;
    }
    internal void Confirm(IReadOnlyList<BehaviourInstance> instances, IReadOnlyList<SupportedBehaviour>? definitions = null)
    {
        Clear();
        for (var i = 0; i < instances.Count; i++)
        {
            _instances.Add(instances[i]);
            _definitions.Add(definitions?[i]);
        }
    }
    internal void Clear()
    {
        _instances.Clear();
        _definitions.Clear();
        _grantedConditions.Clear();
    }
}
