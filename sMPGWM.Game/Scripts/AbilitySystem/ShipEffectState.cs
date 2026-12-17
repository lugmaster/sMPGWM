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
    private readonly ShipRuntime _owner;
    private StatModifier[][]? _replicaModifiers;
    private long _tick;
    private int _disabledMask;

    internal ShipEffectState(StatsController stats, ShipRuntime owner)
    {
        _owner = owner;
        _stats = stats;
        Active = _instances.AsReadOnly();
    }

    public IReadOnlyList<BehaviourInstance> Active { get; }
    internal long Revision { get; private set; }
    internal AbilityRuntime? Runtime { get; set; }
    internal bool Disables(DisabledCapability capability) => (_disabledMask & (1 << (int)capability)) != 0;

    internal bool Apply(SupportedBehaviour definition, long tick, long identity, out bool created,
        BehaviourSource source = default, string? casterId = null, int faction = 0, TargetCategories affectedTargets = TargetCategories.None)
    {
        if (tick < 0 || identity <= 0) throw new ArgumentOutOfRangeException(nameof(tick));
        var data = definition.Definition;
        if (!source.IsValid || (data.Lifetime.Kind == BehaviourLifetimeKind.UntilRemoved) != (source.Kind != BehaviourSourceKind.None))
            throw new ArgumentException("Behaviour source does not match lifetime.", nameof(source));
        var deadline = source.Kind == BehaviourSourceKind.None ? checked(tick + definition.DurationTicks) : 0;
        var next = definition.Interval == 0 ? 0 : checked(tick + definition.Interval);
        _tick = tick;
        created = false;
        if (!CanStack(data, source, out var refresh, out var replace)) return false;
        if (refresh >= 0)
        {
            _instances[refresh] = _instances[refresh] with
                { Deadline = deadline, CasterId = casterId, Faction = faction, AffectedTargets = affectedTargets };
            Revision++;
            return true;
        }
        if (replace >= 0) Remove(replace, BehaviourRemovalReason.Replaced);
        if (_instances.Count >= ShipRuntime.MaxBehaviours) return false;
        var instance = new BehaviourInstance(data.Id, identity, deadline)
            { Source = source, NextTick = next, CasterId = casterId, Faction = faction, AffectedTargets = affectedTargets };
        Install(_stats, definition, instance, 0, tick);
        _instances.Add(instance);
        _definitions.Add(definition);
        _lastContinuousTicks.Add(-1);
        Revision++;
        created = true;
        if (data.OnApplyEffectId != null) Runtime?.Hook(_owner, data.OnApplyEffectId, instance, tick);
        return true;
    }

    internal bool CanStack(BehaviourDefinition data, BehaviourSource source, out int refresh, out int replace)
    {
        refresh = replace = -1;
        var first = -1;
        var count = 0;
        for (var i = 0; i < _instances.Count; i++)
        {
            var active = _instances[i];
            if (active.DefinitionId != data.Id || active.Source != source) continue;
            if (data.Stacking.Policy == StackingPolicy.Discard) return false;
            if (data.Stacking.Policy == StackingPolicy.RefreshDuration)
            {
                refresh = i;
                return true;
            }
            if (first < 0) first = i;
            count++;
        }
        if (count >= data.Stacking.MaxStacks)
        {
            if (data.Stacking.Overflow != StackOverflowPolicy.ReplaceOldest) return false;
            replace = first;
            return true;
        }
        return _instances.Count < ShipRuntime.MaxBehaviours;
    }

    internal static double Install(StatsController stats, SupportedBehaviour prepared, BehaviourInstance active,
        double used, long tick)
    {
        var source = new StatContributionSource(StatContributionKind.Effect, active.RuntimeId);
        if (active.Suppressed)
        {
            stats.RemoveSource(source);
            return used;
        }
        Span<StatModifier> modifiers = stackalloc StatModifier[StatsController.MaximumModifiersPerSource];
        var count = CalculateModifiers(prepared, active, tick, modifiers, ref used);
        stats.SetSource(source, modifiers[..count]);
        return used;
    }

    private static int CalculateModifiers(SupportedBehaviour prepared, in BehaviourInstance active,
        long tick, Span<StatModifier> modifiers, ref double used)
    {
        var scale = active.FadeDeadline == 0 ? 1 : Math.Clamp((active.FadeDeadline - tick) / (double)prepared.FadeTicks, 0, 1);
        var count = 0;
        foreach (var m in prepared.Modifiers) modifiers[count++] = m with { Value = m.Value * scale };
        if (prepared.Periodic is { } periodic)
        {
            var remaining = prepared.Definition.PeriodicAccumulator!.MaxPerTarget - used;
            var value = Math.Min(Math.Max(0, remaining), Math.Abs(periodic.Value) * active.EarnedTicks);
            used += value;
            modifiers[count++] = periodic with { Value = Math.CopySign(value * scale, periodic.Value) };
        }
        return count;
    }

    private static double UsedBefore(IReadOnlyList<BehaviourInstance> active, int index, SupportedBehaviour prepared)
    {
        if (prepared.Periodic is not { } periodic) return 0;
        var used = 0d;
        for (var i = 0; i < index; i++)
            if (active[i].DefinitionId == prepared.Definition.Id && !active[i].Suppressed)
                used += Math.Abs(periodic.Value) * active[i].EarnedTicks;
        return used;
    }

    internal static void Rebuild(StatsController stats, IReadOnlyList<BehaviourInstance> active,
        IReadOnlyList<SupportedBehaviour> prepared, long tick)
    {
        for (var i = 0; i < active.Count; i++)
            Install(stats, prepared[i], active[i], UsedBefore(active, i, prepared[i]), tick);
    }

    private void Recompute(SupportedBehaviour prepared)
    {
        var used = 0d;
        for (var i = 0; i < _instances.Count; i++)
            if (_definitions[i] == prepared) used = Install(_stats, prepared, _instances[i], used, _tick);
    }

    private void Remove(int index, BehaviourRemovalReason? reason = BehaviourRemovalReason.SourceLost)
    {
        var active = _instances[index];
        var prepared = _definitions[index];
        _stats.RemoveSource(new(StatContributionKind.Effect, active.RuntimeId));
        _instances.RemoveAt(index);
        _definitions.RemoveAt(index);
        _lastContinuousTicks.RemoveAt(index);
        Revision++;
        if (prepared == null) return;
        if (prepared.Periodic != null) Recompute(prepared);
        if (reason == null)
        {
            if (prepared.Definition.OnExpireEffectId is { } id && !active.Suppressed) Runtime?.Hook(_owner, id, active, _tick);
        }
        else if (prepared.Definition.OnRemove is { } hook)
        {
            for (var i = 0; i < hook.ExceptReasons.Count; i++) if (hook.ExceptReasons[i] == reason) return;
            Runtime?.Hook(_owner, hook.EffectId, active, _tick);
        }
    }

    private static bool Includes(IReadOnlyList<string> values, string id)
    {
        for (var i = 0; i < values.Count; i++) if (values[i] == id) return true;
        return false;
    }

    private static bool Matches(BehaviourDefinition data, BehaviourSelector selector)
    {
        if (!data.OrdinaryRemoval || selector.Disposition != null && selector.Disposition != data.Disposition) return false;
        for (var i = 0; i < selector.ClassificationIds.Count; i++)
            if (!Includes(data.ClassificationIds, selector.ClassificationIds[i])) return false;
        for (var i = 0; i < selector.ModifiedStatIds.Count; i++)
        {
            var stat = selector.ModifiedStatIds[i];
            var found = data.PeriodicAccumulator?.Modifier.StatId == stat;
            for (var j = 0; j < data.Modifiers.Count; j++) if (data.Modifiers[j].StatId == stat) found = true;
            if (!found) return false;
        }
        return true;
    }

    internal bool CanDispel(BehaviourSelector selector)
    {
        foreach (var prepared in _definitions)
            if (prepared != null && Matches(prepared.Definition, selector)) return true;
        return false;
    }

    internal int Dispel(RemoveBehavioursEffect effect, long tick)
    {
        _tick = tick;
        var removed = 0;
        var maxId = _instances.Count == 0 ? 0 : _instances[^1].RuntimeId;
        for (var i = 0; i < _instances.Count && removed < (effect.MaxCount ?? ShipRuntime.MaxBehaviours);)
        {
            if (_instances[i].RuntimeId > maxId || _definitions[i] is not { } prepared ||
                !Matches(prepared.Definition, effect.Selector)) { i++; continue; }
            Remove(i, BehaviourRemovalReason.Dispel);
            removed++;
        }
        return removed;
    }

    internal bool SetCoverage(string id, bool covered, long tick)
    {
        _tick = tick;
        for (var i = 0; i < _instances.Count; i++)
        {
            var instance = _instances[i];
            if (instance.DefinitionId != id || instance.Source.Kind != BehaviourSourceKind.Cloud) continue;
            var prepared = _definitions[i]!;
            if (covered == (instance.FadeDeadline == 0)) return true;
            if (!covered && prepared.FadeTicks == 0) { Remove(i); return true; }
            _instances[i] = instance with { FadeDeadline = covered ? 0 : checked(tick + prepared.FadeTicks) };
            Recompute(prepared);
            Revision++;
            return true;
        }
        return false;
    }

    internal bool Expire(long tick)
    {
        _tick = tick;
        var previous = Revision;
        for (var i = _instances.Count - 1; i >= 0; i--)
        {
            if (i >= _instances.Count) continue;
            var active = _instances[i];
            var prepared = _definitions[i];
            if (!active.IsSourceBound && tick >= active.Deadline) { Remove(i, null); continue; }
            if (prepared == null) continue;
            if (active.FadeDeadline > 0)
            {
                if (tick >= active.FadeDeadline) { Remove(i); continue; }
                Recompute(prepared);
                Revision++;
            }
            if (active.NextTick == 0 || tick < active.NextTick) continue;
            var periodic = prepared.Definition.PeriodicAccumulator!;
            var blocked = active.Suppressed;
            for (var j = 0; j < periodic.BlockedByConditions.Count; j++)
                if (Includes(_owner.Conditions, periodic.BlockedByConditions[j])) blocked = true;
            var steps = (tick - active.NextTick) / prepared.Interval + 1;
            _instances[i] = active with { NextTick = checked(active.NextTick + steps * prepared.Interval),
                EarnedTicks = blocked ? active.EarnedTicks : checked(active.EarnedTicks + (int)steps) };
            Recompute(prepared);
            Revision++;
        }
        return previous != Revision;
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
        while (_instances.Count > 0) Remove(_instances.Count - 1, BehaviourRemovalReason.Death);
    }
    internal bool RemoveBlocked(IReadOnlyList<string> conditions)
    {
        var changed = false;
        for (var i = _instances.Count - 1; i >= 0; i--)
        {
            if (_definitions[i]?.Definition is not { } definition) continue;
            var blocked = false;
            for (var j = 0; j < definition.BlockedByConditions.Count && !blocked; j++)
                blocked = Includes(conditions, definition.BlockedByConditions[j]);
            if (definition.BlockedPolicy == BlockedBehaviourPolicy.Suppress)
            {
                if (blocked == _instances[i].Suppressed) continue;
                _instances[i] = _instances[i] with { Suppressed = blocked };
                Recompute(_definitions[i]!);
                Revision++;
            }
            else if (blocked) Remove(i);
            else continue;
            changed = true;
        }
        return changed;
    }
    internal void SynchronizeConditions(List<string> conditions)
    {
        foreach (var condition in _grantedConditions) conditions.Remove(condition);
        _grantedConditions.Clear();
        _disabledMask = 0;
        for (var i = 0; i < _definitions.Count; i++)
        {
            if (_definitions[i] is not { } prepared) continue;
            if (!_instances[i].Suppressed) _disabledMask |= prepared.DisabledMask;
            AddConditions(prepared.Definition.GrantedConditions);
            if (_instances[i].EarnedTicks > 0) AddConditions(prepared.Definition.GrantedConditionsAfterFirstTick);
        }
        void AddConditions(IReadOnlyList<string> ids)
        {
            for (var j = 0; j < ids.Count; j++)
            {
                var condition = ids[j];
                if (!_grantedConditions.Contains(condition)) _grantedConditions.Add(condition);
                if (!conditions.Contains(condition)) conditions.Add(condition);
            }
        }
    }
    internal bool ProtectFromLethalDamage(double capacity, out double health)
    {
        for (var i = 0; i < _instances.Count; i++)
        {
            if (_instances[i].Suppressed || _definitions[i]?.Definition.LethalProtection is not { } protection) continue;
            health = capacity * protection.HealthFraction;
            if (protection.ConsumeOnSuccess) Remove(i, BehaviourRemovalReason.Consumed);
            return true;
        }
        health = 0;
        return false;
    }

    private void ConfirmModifiers(SupportedBehaviour prepared, int index)
    {
        var active = _instances[index];
        var modifiers = prepared.Modifiers;
        if (active.FadeDeadline != 0 || prepared.Periodic != null)
        {
            // Compiled modifiers are shared by every ship. Only dynamic values need a per-replica buffer.
            _replicaModifiers ??= new StatModifier[ShipRuntime.MaxBehaviours][];
            var count = modifiers.Length + (prepared.Periodic == null ? 0 : 1);
            if (_replicaModifiers[index]?.Length != count) _replicaModifiers[index] = new StatModifier[count];
            modifiers = _replicaModifiers[index];
            var used = UsedBefore(_instances, index, prepared);
            CalculateModifiers(prepared, active, _tick, modifiers, ref used);
            StatsController.SortCompiledModifiers(modifiers);
        }
        _stats.ConfirmEffect(active.RuntimeId, modifiers);
    }

    internal void Confirm(IReadOnlyList<BehaviourInstance> instances, IReadOnlyList<SupportedBehaviour>? definitions = null, long completedTick = -1,
        AbilityDefinitions? abilities = null)
    {
        var changed = instances.Count != _instances.Count;
        for (var i = 0; !changed && i < instances.Count; i++)
            changed = instances[i] != _instances[i] || instances[i].FadeDeadline != 0 && completedTick != _tick;
        if (changed) Revision++;
        _tick = completedTick;
        Clear();
        for (var i = 0; i < instances.Count; i++)
        {
            _instances.Add(instances[i]);
            var prepared = definitions?[i];
            if (prepared == null && abilities != null) abilities.TryGetBehaviour(instances[i].DefinitionId, out prepared);
            if (!instances[i].Suppressed && prepared != null)
            {
                _disabledMask |= prepared.DisabledMask;
                if (abilities != null) ConfirmModifiers(prepared, i);
            }
            _definitions.Add(prepared);
            _lastContinuousTicks.Add(completedTick);
        }
    }
    internal void Clear()
    {
        _disabledMask = 0;
        _instances.Clear();
        _definitions.Clear();
        _lastContinuousTicks.Clear();
        _grantedConditions.Clear();
    }
}
