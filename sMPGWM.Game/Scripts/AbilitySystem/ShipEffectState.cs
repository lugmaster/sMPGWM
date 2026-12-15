using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed class ShipEffectState
{
    private readonly List<BehaviourInstance> _instances = new(ShipRuntime.MaxBehaviours);
    private readonly List<SupportedBehaviour?> _definitions = new(ShipRuntime.MaxBehaviours);
    private readonly List<long> _lastContinuousTicks = new(ShipRuntime.MaxBehaviours);
    private readonly List<string> _grantedConditions = new(ShipRuntime.MaxConditions);
    private readonly StatsController _stats;
    public IReadOnlyList<BehaviourInstance> Active { get; }
    internal long Revision { get; private set; }
    internal ShipEffectState(StatsController stats) { _stats = stats; Active = _instances.AsReadOnly(); }
    internal bool Apply(SupportedBehaviour definition, long tick, long identity, out bool created, BehaviourSource source = default)
    {
        if (tick < 0 || identity <= 0) throw new ArgumentOutOfRangeException(nameof(tick));
        if (!source.IsValid || (definition.Definition.Lifetime.Kind == BehaviourLifetimeKind.UntilRemoved) != (source.Kind != BehaviourSourceKind.None))
            throw new ArgumentException("Behaviour source does not match lifetime.", nameof(source));
        var deadline = source.Kind == BehaviourSourceKind.None ? checked(tick + definition.DurationTicks) : 0;
        created = false;
        for (var i = 0; i < _instances.Count; i++)
        {
            var active = _instances[i];
            if (active.DefinitionId != definition.Definition.Id || active.Source != source) continue;
            if (active.Deadline != deadline) Revision++;
            _instances[i] = active with { Deadline = deadline };
            return true;
        }
        if (_instances.Count >= ShipRuntime.MaxBehaviours) return false;
        _stats.SetSource(new(StatContributionKind.Effect, identity), definition.Modifiers);
        _instances.Add(new(definition.Definition.Id, identity, deadline) { Source = source });
        _definitions.Add(definition);
        _lastContinuousTicks.Add(-1);
        Revision++;
        created = true;
        return true;
    }
    private void Remove(int index)
    {
        _stats.RemoveSource(new(StatContributionKind.Effect, _instances[index].RuntimeId));
        _instances.RemoveAt(index);
        _definitions.RemoveAt(index);
        _lastContinuousTicks.RemoveAt(index);
        Revision++;
    }
    internal bool Expire(long tick)
    {
        var changed = false;
        for (var i = _instances.Count - 1; i >= 0; i--)
        {
            if (_instances[i].IsSourceBound || tick < _instances[i].Deadline) continue;
            Remove(i);
            changed = true;
        }
        return changed;
    }
    internal bool Contains(string definitionId, BehaviourSource source)
    {
        foreach (var instance in _instances)
            if (instance.DefinitionId == definitionId && instance.Source == source) return true;
        return false;
    }
    internal bool RemoveSource(string definitionId, BehaviourSource source)
    {
        for (var i = _instances.Count - 1; i >= 0; i--)
            if (_instances[i].DefinitionId == definitionId && _instances[i].Source == source)
            { Remove(i); return true; }
        return false;
    }
    internal bool TryContinuousDamage(string definitionId, BehaviourSource source, long tick, out ContinuousDamageDefinition damage)
    {
        for (var i = 0; i < _instances.Count; i++)
        {
            if (_instances[i].DefinitionId != definitionId || _instances[i].Source != source || tick <= _lastContinuousTicks[i] ||
                _definitions[i]?.Definition.ContinuousDamage is not { } definition) continue;
            _lastContinuousTicks[i] = tick;
            damage = definition;
            return true;
        }
        damage = null!;
        return false;
    }
    internal void RemoveAll()
    {
        for (var i = _instances.Count - 1; i >= 0; i--) Remove(i);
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
    internal void Confirm(IReadOnlyList<BehaviourInstance> instances, IReadOnlyList<SupportedBehaviour>? definitions = null, long completedTick = -1)
    {
        var changed = instances.Count != _instances.Count;
        for (var i = 0; !changed && i < instances.Count; i++)
            changed = instances[i] != _instances[i];
        if (changed) Revision++;
        Clear();
        for (var i = 0; i < instances.Count; i++)
        {
            _instances.Add(instances[i]);
            _definitions.Add(definitions?[i]);
            _lastContinuousTicks.Add(completedTick);
        }
    }
    internal void Clear()
    {
        _instances.Clear();
        _definitions.Clear();
        _lastContinuousTicks.Clear();
        _grantedConditions.Clear();
    }
}
