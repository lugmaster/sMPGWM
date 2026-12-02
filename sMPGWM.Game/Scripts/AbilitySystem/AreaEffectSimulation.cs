using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UniverseSystem;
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
    private readonly ProjectedCelestialIndex _index;
    private readonly int[] _candidates;
    private readonly int[] _occupants;
    private bool _disposed;
    private bool _stepping;
    private bool _dispatching;
    private readonly List<(int Source, ShipController Ship, bool Entered)> _transitions = new(32);
    public event Action<int, ShipController>? ShipEntered;
    public event Action<int, ShipController>? ShipExited;

    public AreaEffectSimulation(GameWorld world, AbilityRuntime abilities, CircularAreaSource[] sources)
    {
        _world = world;
        _abilities = abilities;
        _sources = (CircularAreaSource[])sources.Clone();
        _falloffs = new AreaIntensityFalloff[sources.Length];
        _candidates = new int[sources.Length];
        _occupants = new int[sources.Length];
        var bounds = new Rect2[sources.Length];
        for (var i = 0; i < sources.Length; i++)
        {
            var source = sources[i];
            if (source.Id <= 0 || !source.Position.IsFinite() || !float.IsFinite(source.Radius) || source.Radius <= 0 ||
                !_sourceSlots.TryAdd(source.Id, i)) throw new ArgumentException("Invalid or duplicate circular area source.", nameof(sources));
            bounds[i] = new Rect2(source.Position - Vector2.One * source.Radius, Vector2.One * (2 * source.Radius));
            if (source.BehaviourId is { } id)
            {
                if (!abilities.GameplayCatalogues.Behaviours.TryGetById(id, out var behaviour) || behaviour.ContinuousDamage == null)
                    throw new ArgumentException("Area source requires a continuous behaviour.", nameof(sources));
                _falloffs[i] = behaviour.ContinuousDamage.Falloff;
            }
        }
        _index = new ProjectedCelestialIndex(bounds);
        foreach (var ship in world.Ships) Track(ship);
        world.EntitySpawned += Track;
        world.EntityInactivated += Untrack;
    }

    public bool IsOccupied(int sourceId) => _sourceSlots.TryGetValue(sourceId, out var slot) && _occupants[slot] > 0;

    private void Track(ShipController ship)
    {
        Untrack(ship);
        var collision = ship.GetNode<CollisionPolygon2D>("CollisionPolygon2D");
        var tracked = new TrackedShip(ship, collision, _sources.Length);
        foreach (var behaviour in ship.ShipRuntime.ActiveBehaviours)
        {
            if (behaviour.Source.Kind != BehaviourSourceKind.Area || !_sourceSlots.TryGetValue(behaviour.Source.Index, out var slot) ||
                tracked.Occupied.Contains(slot)) continue;
            tracked.Occupied.Add(slot);
            _occupants[slot]++;
        }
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

    public void Step(SimulationStep step)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_world.AuthoritativeItems) return;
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
        if (!ship.ShipRuntime.IsAlive || tracked.Hull.Length < 3) { ClearOccupancy(tracked); return; }
        var transform = tracked.Collision.GlobalTransform;
        var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
        var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
        for (var i = 0; i < tracked.Hull.Length; i++)
        {
            var vertex = transform * tracked.LocalHull[i];
            tracked.Hull[i] = vertex;
            min = min.Min(vertex);
            max = max.Max(vertex);
        }
        var count = _index.Query(new Rect2(min, max - min), _candidates);
        for (var i = 0; i < count; i++)
        {
            var slot = _candidates[i];
            var source = _sources[slot];
            if (!CircularAreaGeometry.Overlaps(source.Position, source.Radius, tracked.Hull)) continue;
            tracked.Seen[slot] = step.Tick;
            if (!tracked.Occupied.Contains(slot))
            {
                tracked.Occupied.Add(slot);
                _occupants[slot]++;
                _transitions.Add((source.Id, ship, true));
            }
            if (source.BehaviourId is not { } behaviour) continue;
            var owner = BehaviourSource.Area(source.Id);
            var admission = _abilities.ApplySourceBehaviour(ship.ShipRuntime, behaviour, owner, step.Tick);
            if (tracked.Removed) return;
            if (admission != AbilityActivationResult.Accepted) continue;
            var intensity = _falloffs[slot] == AreaIntensityFalloff.Uniform ? 1
                : CircularAreaGeometry.LinearIntensity(source.Position, source.Radius, ship.GlobalPosition, tracked.Hull);
            _abilities.AdvanceSourceBehaviour(ship.ShipRuntime, behaviour, owner, intensity, step);
            if (tracked.Removed) return;
            if (!ship.ShipRuntime.IsAlive) break;
        }
        if (!ship.ShipRuntime.IsAlive) { ClearOccupancy(tracked); return; }
        for (var i = tracked.Occupied.Count - 1; i >= 0; i = Math.Min(i - 1, tracked.Occupied.Count - 1))
            if (tracked.Seen[tracked.Occupied[i]] != step.Tick) Exit(tracked, i);
    }

    private void Exit(TrackedShip tracked, int occupiedIndex)
    {
        var slot = tracked.Occupied[occupiedIndex];
        var source = _sources[slot];
        tracked.Occupied.RemoveAt(occupiedIndex);
        _occupants[slot]--;
        _transitions.Add((source.Id, tracked.Ship, false));
        if (source.BehaviourId is { } behaviour)
            _abilities.RemoveSourceBehaviour(tracked.Ship.ShipRuntime, behaviour, BehaviourSource.Area(source.Id));
    }

    private void ClearOccupancy(TrackedShip tracked)
    {
        while (tracked.Occupied.Count > 0) Exit(tracked, tracked.Occupied.Count - 1);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _world.EntitySpawned -= Track;
        _world.EntityInactivated -= Untrack;
        foreach (var tracked in _ships) tracked.Ship.Releasing -= Untrack;
        foreach (var tracked in _ships)
        {
            ClearOccupancy(tracked);
        }
        _ships.Clear();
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
                if (transition.Entered) ShipEntered?.Invoke(transition.Source, transition.Ship);
                else ShipExited?.Invoke(transition.Source, transition.Ship);
            }
        }
        finally { _transitions.Clear(); _dispatching = false; }
    }

    private sealed class TrackedShip
    {
        public readonly ShipController Ship;
        public readonly CollisionPolygon2D Collision;
        public readonly Vector2[] LocalHull;
        public readonly Vector2[] Hull;
        public readonly long[] Seen;
        public readonly List<int> Occupied = new(16);
        public bool Removed;
        public TrackedShip(ShipController ship, CollisionPolygon2D collision, int sourceCount)
        {
            Ship = ship;
            Collision = collision;
            LocalHull = collision.Polygon;
            Hull = new Vector2[LocalHull.Length];
            Seen = new long[sourceCount];
            Array.Fill(Seen, -1);
        }
    }
}
