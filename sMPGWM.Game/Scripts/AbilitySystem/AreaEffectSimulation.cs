using System;
using System.Collections.Generic;
using Godot;
using BitOperations = System.Numerics.BitOperations;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed class AreaEffectSimulation : IDisposable
{
    private readonly GameWorld _world;
    private readonly AbilityRuntime _abilities;
    private readonly CircularAreaSource[] _sources;
    private readonly AreaIntensityFalloff[] _falloffs;
    private readonly Dictionary<int, int> _sourceSlots = new();
    private readonly List<TrackedShip> _ships = new();
    private readonly NativeCircularArea[] _areas;

    private readonly int[] _occupants;
    private bool _disposed;
    private bool _stepping;
    private bool _dispatching;
    private readonly List<(int Source, TrackedShip Tracked, bool Entered)> _transitions = new(32);
    public event Action<int, ShipController>? ShipEntered;
    public event Action<int, ShipController>? ShipExited;

    public AreaEffectSimulation(GameWorld world, AbilityRuntime abilities, CircularAreaSource[] sources)
    {
        _world = world;
        _abilities = abilities;
        _sources = (CircularAreaSource[])sources.Clone();
        _falloffs = new AreaIntensityFalloff[sources.Length];
        _areas = new NativeCircularArea[sources.Length];
        _occupants = new int[sources.Length];
        for (var i = 0; i < sources.Length; i++)
        {
            var source = sources[i];
            if (source.Id <= 0 || !source.Position.IsFinite() || !float.IsFinite(source.Radius) || source.Radius <= 0 ||
                !_sourceSlots.TryAdd(source.Id, i)) throw new ArgumentException("Invalid or duplicate circular area source.", nameof(sources));
            if (source.BehaviourId is { } id)
            {
                if (!abilities.GameplayCatalogues.Behaviours.TryGetById(id, out var behaviour) || behaviour.ContinuousDamage == null)
                    throw new ArgumentException("Area source requires a continuous behaviour.", nameof(sources));
                _falloffs[i] = behaviour.ContinuousDamage.Falloff;
            }
        }
        for (var i = 0; i < sources.Length; i++)
        {
            var slot = i;
            _areas[i] = new NativeCircularArea(sources[i].Position, sources[i].Radius);
            _areas[i].Entered += ship => Enter(slot, ship);
            _areas[i].Exited += ship => Leave(slot, ship);
            world.AddChild(_areas[i]);
        }
        foreach (var ship in world.Ships) Track(ship);
        world.EntitySpawned += Track;
        world.EntityInactivated += Untrack;
    }

    public bool IsOccupied(int sourceId) => _sourceSlots.TryGetValue(sourceId, out var slot) && _occupants[slot] > 0;

    private void Track(ShipController ship)
    {
        if (_disposed) return;
        Untrack(ship);
        if (_disposed || !_world.Entities.TryGetValue(ship.EntityId, out var registered) || !ReferenceEquals(registered, ship)) return;
        var tracked = new TrackedShip(ship);
        foreach (var behaviour in ship.ShipRuntime.ActiveBehaviours)
            if (behaviour.Source.Kind == BehaviourSourceKind.Area && _sourceSlots.TryGetValue((int)behaviour.Source.Index, out var slot) &&
                !tracked.PendingSources.Contains(slot)) tracked.PendingSources.Add(slot);
        _ships.Add(tracked);
        ship.Releasing += Untrack;
    }

    private void Untrack(ShipController ship)
    {
        for (var i = _ships.Count - 1; i >= 0; i--)
        {
            var tracked = _ships[i];
            if (!ReferenceEquals(tracked.Ship, ship)) continue;
            tracked.Removed = true;
            ship.Releasing -= Untrack;
            _ships.RemoveAt(i);
            ClearOccupancy(tracked);
            break;
        }
        DispatchTransitions();
    }

    internal static void StepTemporary(GameWorld world, AbilityRuntime runtime, long tick)
    {
        if (!world.AuthoritativeItems || world.Areas.Count == 0) return;
        var areas = world.Areas;
        var data = runtime.GameplayCatalogues;
        for (var i = areas.Count - 1; i >= 0; i--)
            if (areas[i].Deadline <= tick)
            {
                areas.RemoveAt(i);
                world.AreasChanged();
            }
        foreach (var ship in world.Ships)
        {
            var target = ship.ShipRuntime;
            if (!target.IsAlive) continue;
            // Each bit represents one of the world's 64 fields. Test geometry only once per ship and field.
            var covered = 0UL;
            for (var i = 0; i < areas.Count; i++)
            {
                var area = areas[i];
                var effect = (CreateAreaEffect)data.Effects.All[area.Effect];
                if (Covers(ship, area, data.Targeting.GetById(effect.TargetingId))) covered |= 1UL << i;
            }
            var active = target.ActiveBehaviours;
            for (var i = active.Count - 1; i >= 0; i--)
            {
                var instance = active[i];
                if (instance.Source.Kind != BehaviourSourceKind.Cloud) continue;
                var remaining = covered;
                while (remaining != 0 && !instance.CoveredBy(areas[BitOperations.TrailingZeroCount(remaining)]))
                    remaining &= remaining - 1;
                if (remaining == 0) target.SetCoverage(instance, null, tick);
            }
            while (covered != 0)
            {
                var first = BitOperations.TrailingZeroCount(covered);
                var area = areas[first];
                var key = area.StackGroup;
                var group = 1UL << first;
                for (var bits = covered & (covered - 1); bits != 0; bits &= bits - 1)
                {
                    var i = BitOperations.TrailingZeroCount(bits);
                    if (areas[i].StackGroup == key) group |= 1UL << i;
                }
                covered &= ~group;
                var policy = area.Ability?.StackingPolicy;
                if (policy?.Independent != true)
                {
                    ApplyCloud(target, area, runtime, tick);
                    continue;
                }
                // Fields are in creation order. Skip older overlaps before applying to avoid replacing them every tick.
                while (BitOperations.PopCount(group) > policy.MaxStacks) group &= group - 1;
                for (; group != 0; group &= group - 1)
                    ApplyCloud(target, areas[BitOperations.TrailingZeroCount(group)], runtime, tick);
            }
        }
    }

    private static void ApplyCloud(ShipRuntime target, in TemporaryArea area, AbilityRuntime runtime, long tick)
    {
        var owner = area.Ability?.StackingPolicy.Independent == true ? area.Id : 0;
        if (target.ShipEffectState.TryGetCloud(area.StackGroup, owner, out var current))
        {
            target.SetCoverage(current, area, tick);
            return;
        }
        var data = runtime.GameplayCatalogues;
        var effect = (CreateAreaEffect)data.Effects.All[area.Effect];
        if (!data.AbilityDefinitions.TryGetBehaviour(effect.BehaviourId, out var behaviour) ||
            target.Blocked(behaviour.Definition.BlockedByConditions)) return;
        target.ShipEffectState.Runtime = runtime;
        if (target.ApplyBehaviour(behaviour, tick, runtime.NextIdentity(), out _, new(BehaviourSourceKind.Cloud, area.Id),
            area.CasterId, area.Faction, area.AffectedTargets, area.SourceId, area.Ability, area.Effect + 1))
            target.PublishChanges();
    }

    internal static bool Covers(ShipController ship, TemporaryArea area, TargetingDefinition profile) =>
        area.AffectedTargets.Allows(area.Faction, ship.ShipRuntime.FactionId, ship.EntityId == area.CasterId) &&
        AbilityRuntime.Eligible(ship.ShipRuntime, profile) &&
        ship.GlobalPosition.DistanceSquaredTo(area.Centre) <= area.Radius * area.Radius;

    public void Step(SimulationStep step)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_world.AuthoritativeItems) return;
        if (_stepping) throw new InvalidOperationException("Area effects cannot be advanced recursively.");
        _stepping = true;
        try
        {
            var shipIndex = 0;
            while (shipIndex < _ships.Count)
            {
                var tracked = _ships[shipIndex];
                StepShip(tracked, step);
                if (shipIndex < _ships.Count && ReferenceEquals(_ships[shipIndex], tracked)) shipIndex++;
            }
        }
        finally { _stepping = false; }
        DispatchTransitions();
    }

    private void StepShip(TrackedShip tracked, SimulationStep step)
    {
        var ship = tracked.Ship;
        if (!_world.Entities.TryGetValue(ship.EntityId, out var registered) || !ReferenceEquals(registered, ship))
        { Untrack(ship); return; }
        if (!ship.ShipRuntime.IsAlive) { ClearOccupancy(tracked); return; }
        if (tracked.ReconcileAfterFrame != 0 && Engine.GetPhysicsFrames() >= tracked.ReconcileAfterFrame)
        {
            tracked.ReconcileAfterFrame = 0;
            // Body reuse may not emit another entry. Consult Godot's updated overlap cache once per life.
            for (var slot = 0; slot < _areas.Length; slot++)
                if (_areas[slot].ReadyForMembership && _areas[slot].OverlapsBody(ship)) Enter(slot, ship);
        }
        for (var i = tracked.PendingSources.Count - 1; i >= 0; i = Math.Min(i - 1, tracked.PendingSources.Count - 1))
        {
            var slot = tracked.PendingSources[i];
            if (_areas[slot].Active && (tracked.ReconcileAfterFrame != 0 || !_areas[slot].ReadyForMembership)) continue;
            tracked.PendingSources.RemoveAt(i);
            if (!tracked.Occupied.Contains(slot)) RemoveBehaviour(tracked, slot);
            if (tracked.Removed) return;
        }
        var occupiedIndex = 0;
        while (occupiedIndex < tracked.Occupied.Count)
        {
            var slot = tracked.Occupied[occupiedIndex];
            Advance(tracked, slot, step);
            if (tracked.Removed) return;
            if (!ship.ShipRuntime.IsAlive) break;
            if (occupiedIndex < tracked.Occupied.Count && tracked.Occupied[occupiedIndex] == slot) occupiedIndex++;
        }
        if (!ship.ShipRuntime.IsAlive) { ClearOccupancy(tracked); return; }
    }

    private void Advance(TrackedShip tracked, int slot, SimulationStep step)
    {
        var source = _sources[slot];
        if (!_areas[slot].ReadyForMembership || source.BehaviourId is not { } behaviour) return;
        var ship = tracked.Ship;
        var owner = BehaviourSource.Area(source.Id);
        var admission = _abilities.ApplySourceBehaviour(ship.ShipRuntime, behaviour, owner, step.Tick);
        if (tracked.Removed || !_areas[slot].ReadyForMembership || !tracked.Occupied.Contains(slot) ||
            admission != AbilityActivationResult.Accepted) return;
        var intensity = _falloffs[slot] == AreaIntensityFalloff.Uniform ? 1
            : Math.Clamp(1 - ship.GlobalPosition.DistanceTo(source.Position) / source.Radius, 0, 1);
        _abilities.AdvanceSourceBehaviour(ship.ShipRuntime, behaviour, owner, intensity, step);
    }

    public void SetActive(int sourceId, bool active)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var slot = _sourceSlots[sourceId];
        if (_areas[slot].Active == active) return;
        _areas[slot].SetActive(active);
        if (!active)
        {
            var i = 0;
            while (i < _ships.Count)
            {
                var tracked = _ships[i];
                var index = tracked.Occupied.IndexOf(slot);
                if (index >= 0) Exit(tracked, index);
                if (!tracked.Removed && tracked.PendingSources.Remove(slot)) RemoveBehaviour(tracked, slot);
                if (i < _ships.Count && ReferenceEquals(_ships[i], tracked)) i++;
            }
        }
        DispatchTransitions();
    }

    private void Enter(int slot, ShipController ship)
    {
        if (_disposed || !_areas[slot].ReadyForMembership) return;
        foreach (var tracked in _ships)
        {
            if (!ReferenceEquals(tracked.Ship, ship) || Engine.GetPhysicsFrames() < tracked.ReconcileAfterFrame || !ship.ShipRuntime.IsAlive || tracked.Occupied.Contains(slot)) continue;
            tracked.Occupied.Add(slot);
            _occupants[slot]++;
            _transitions.Add((_sources[slot].Id, tracked, true));
            break;
        }
        DispatchTransitions();
    }

    private void Leave(int slot, ShipController ship)
    {
        if (_disposed) return;
        foreach (var tracked in _ships)
        {
            if (!ReferenceEquals(tracked.Ship, ship)) continue;
            var index = tracked.Occupied.IndexOf(slot);
            if (index >= 0) Exit(tracked, index);
            break;
        }
        DispatchTransitions();
    }

    private void Exit(TrackedShip tracked, int occupiedIndex)
    {
        var slot = tracked.Occupied[occupiedIndex];
        var source = _sources[slot];
        tracked.Occupied.RemoveAt(occupiedIndex);
        _occupants[slot]--;
        _transitions.Add((source.Id, tracked, false));
        RemoveBehaviour(tracked, slot);
    }

    private void RemoveBehaviour(TrackedShip tracked, int slot)
    {
        var source = _sources[slot];
        if (_world.AuthoritativeItems && source.BehaviourId is { } behaviour)
            _abilities.RemoveSourceBehaviour(tracked.Ship.ShipRuntime, behaviour, BehaviourSource.Area(source.Id));
    }

    private void ClearOccupancy(TrackedShip tracked)
    {
        while (tracked.Occupied.Count > 0) Exit(tracked, tracked.Occupied.Count - 1);
        while (tracked.PendingSources.Count > 0)
        {
            var slot = tracked.PendingSources[^1];
            tracked.PendingSources.RemoveAt(tracked.PendingSources.Count - 1);
            RemoveBehaviour(tracked, slot);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _world.EntitySpawned -= Track;
        _world.EntityInactivated -= Untrack;
        foreach (var area in _areas) area.Release();
        while (_ships.Count > 0) Untrack(_ships[^1].Ship);
        DispatchTransitions();
    }

    private void DispatchTransitions()
    {
        if (_stepping || _dispatching) return;
        _dispatching = true;
        try
        {
            for (var i = 0; i < _transitions.Count; i++)
            {
                var transition = _transitions[i];
                if (transition.Entered)
                {
                    if (!transition.Tracked.Removed && transition.Tracked.Occupied.Contains(_sourceSlots[transition.Source]))
                        ShipEntered?.Invoke(transition.Source, transition.Tracked.Ship);
                }
                else ShipExited?.Invoke(transition.Source, transition.Tracked.Ship);
            }
        }
        finally { _transitions.Clear(); _dispatching = false; }
    }

    private sealed class TrackedShip
    {
        public readonly ShipController Ship;
        public readonly List<int> Occupied = new(16);
        public readonly List<int> PendingSources = new();
        public ulong ReconcileAfterFrame = Engine.GetPhysicsFrames() + 2;
        public bool Removed;
        public TrackedShip(ShipController ship) => Ship = ship;
    }
}
