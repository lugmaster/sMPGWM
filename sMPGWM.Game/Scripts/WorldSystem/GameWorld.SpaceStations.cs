using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly List<SpaceStationInstance> _spaceStations = new();
    private readonly Dictionary<long, SpaceStationInstance> _stationById = new();
    private readonly HashSet<long> _physicalStations = new();
    private readonly HashSet<long> _incomingStationIds = new();
    private SpaceStationPool? _stationPool;
    private bool _stationReconcileQueued;
    private SceneTree? _stationReconcileTree;
    public IReadOnlyList<SpaceStationInstance> SpaceStations => _spaceStations;
    public PreparedSpaceStationCatalogue? StationAssets { get; private set; }

    public void GenerateSpaceStations()
    {
        if (!AuthoritativeItems || Universe == null || _spaceStations.Count != 0)
            throw new InvalidOperationException("Station generation requires a new authoritative universe.");
        var assets = SpaceStationPreparation.Current ?? throw new InvalidOperationException("Station assets are not ready.");
        var definitions = GameplayDefinitions.Current.SpaceStations.All;
        var definitionIndex = -1;
        for (var i = 0; i < definitions.Count; i++)
            if (definitions[i].Id == "trading_station") { definitionIndex = i; break; }
        if (definitionIndex < 0) throw new InvalidOperationException("Missing trading_station definition.");
        var radius = assets.Get(definitionIndex).Radius;
        var instances = SpaceStationPlacement.Generate(Universe, definitions[definitionIndex], definitionIndex, radius,
            StationPlacementClear);
        var snapshots = new SpaceStationSnapshot[instances.Length];
        for (var i = 0; i < instances.Length; i++) snapshots[i] = SpaceStationSnapshot.Capture(instances[i]);
        if (!ApplySpaceStations(snapshots, true)) throw new InvalidOperationException("Invalid generated stations.");
    }

    private bool StationPlacementClear(Vector2 position, float radius)
    {
        if (Asteroids != null && _asteroidAssets != null)
            foreach (var asteroid in Asteroids.Instances)
            {
                var asteroidRadius = _asteroidAssets.Appearances[asteroid.AppearanceIndex].Texture.GetSize().Length() * .5f;
                var separation = radius + asteroidRadius + 64;
                if (position.DistanceSquaredTo(asteroid.Position) < separation * separation) return false;
            }
        if (Population is { } population)
        {
            foreach (var player in population.Definition.Players)
                for (var i = 0; i < 10; i++)
                    if (position.DistanceSquaredTo(player.Position(i)) < (radius + 256) * (radius + 256)) return false;
            foreach (var agent in population.Definition.Agents)
                if (position.DistanceSquaredTo(agent.Position) < (radius + agent.Radius + 256) * (radius + agent.Radius + 256)) return false;
        }
        return true;
    }

    public bool IsSelectableSpaceStation(SpaceStationInstance station) => station.Active && !station.Runtime.Destroyed &&
        _stationById.TryGetValue(station.Id, out var current) && ReferenceEquals(current, station);

    public SpaceStationInstance? PickSpaceStation(Vector2 position)
    {
        if (!position.IsFinite() || StationAssets == null) return null;
        SpaceStationInstance? chosen = null;
        var closest = float.PositiveInfinity;
        foreach (var station in _spaceStations)
        {
            if (!IsSelectableSpaceStation(station)) continue;
            var local = position - station.Position;
            foreach (var polygon in StationAssets.Get(station.DefinitionIndex).Polygons)
            {
                if (!Geometry2D.IsPointInPolygon(local, polygon)) continue;
                var distance = local.LengthSquared();
                if (distance < closest || distance == closest && station.Id < chosen!.Id)
                { chosen = station; closest = distance; }
                break;
            }
        }
        return chosen;
    }

    public DamageResult DamageSpaceStation(long id, double amount, double simulationTime)
    {
        if (!AuthoritativeItems || !_stationById.TryGetValue(id, out var station) || !IsSelectableSpaceStation(station)) return default;
        var result = station.Runtime.Damage(amount, simulationTime);
        if (result.ShieldDamage == 0 && result.HealthDamage == 0) return result;
        station.Revision = checked(station.Revision + 1);
        if (station.Runtime.Destroyed)
        {
            ReleaseStationShips(id);
            station.Active = false;
            _stationPool?.Suppress(id);
            QueueStationReconcile();
        }
        return result;
    }

    public void StepSpaceStations(SimulationStep step)
    {
        if (!AuthoritativeItems || _spaceStations.Count == 0) return;
        UpdateUniverseChunks();
        var time = step.Tick * SimulationTiming.DeltaSeconds;
        var reconcile = false;
        foreach (var station in _spaceStations)
        {
            var runtime = station.Runtime;
            var active = !runtime.Destroyed && (StationHasDockedShips(station.Id) ||
                UniverseChunks.CachedChunks.Contains(UniverseChunkCoordinator.ChunkAt(station.Position)));
            var changed = active != station.Active;
            if (active || station.Active)
            {
                var health = runtime.Health;
                var shield = runtime.Shield;
                var downtime = runtime.ShieldDowntimeRemaining;
                runtime.Refresh(time);
                changed |= health != runtime.Health || shield != runtime.Shield || downtime != runtime.ShieldDowntimeRemaining;
            }
            reconcile |= active != station.Active;
            station.Active = active;
            if (changed) station.Revision = checked(station.Revision + 1);
        }
        if (reconcile) QueueStationReconcile();
    }

    public SpaceStationSnapshot[] CaptureSpaceStations()
    {
        var result = new SpaceStationSnapshot[_spaceStations.Count];
        for (var i = 0; i < result.Length; i++) result[i] = SpaceStationSnapshot.Capture(_spaceStations[i]);
        return result;
    }

    public bool ValidateSpaceStations(ReadOnlySpan<SpaceStationSnapshot> snapshots, bool baseline)
    {
        if (snapshots.Length > SpaceStationSnapshot.MaxStations || baseline && _spaceStations.Count != 0 && snapshots.Length != _spaceStations.Count) return false;
        if (snapshots.Length == 0) return !baseline || _spaceStations.Count == 0;
        if (Universe == null || SpaceStationPreparation.Current == null) return false;
        var definitions = GameplayDefinitions.Current.SpaceStations.All;
        _incomingStationIds.Clear();
        foreach (var snapshot in snapshots)
        {
            if (!snapshot.IsValid || !_incomingStationIds.Add(snapshot.Id) || snapshot.DefinitionIndex >= definitions.Count) return false;
            var planetFound = false;
            foreach (var body in Universe.Bodies)
                if (body.Id == snapshot.PlanetId && body.Role == UniverseBodyRole.Planet) { planetFound = true; break; }
            if (!planetFound) return false;
            var definition = definitions[snapshot.DefinitionIndex];
            if (snapshot.Health > definition.Health || snapshot.Shield > definition.ShieldCapacity ||
                snapshot.ShieldDowntimeRemaining > definition.DownTime / 1000) return false;
            try { _ = UniverseChunkCoordinator.ChunkAt(snapshot.Position); }
            catch (ArgumentOutOfRangeException) { return false; }
            if (_stationById.TryGetValue(snapshot.Id, out var current))
            {
                if (snapshot.DefinitionIndex != current.DefinitionIndex || snapshot.PlanetId != current.PlanetId ||
                    snapshot.Position != current.Position || snapshot.Revision < current.Revision ||
                    snapshot.LastRefreshTime < current.Runtime.LastRefreshTime || current.Runtime.Destroyed && !snapshot.Destroyed) return false;
                if (snapshot.Revision == current.Revision &&
                    snapshot with { LastRefreshTime = current.Runtime.LastRefreshTime } != SpaceStationSnapshot.Capture(current)) return false;
            }
            else if (!baseline || _spaceStations.Count != 0) return false;
        }
        return true;
    }

    public bool ApplySpaceStations(ReadOnlySpan<SpaceStationSnapshot> snapshots, bool baseline)
    {
        if (!ValidateSpaceStations(snapshots, baseline)) return false;
        if (snapshots.Length == 0) return true;
        StationAssets = SpaceStationPreparation.Current!;
        foreach (var snapshot in snapshots)
        {
            if (!_stationById.TryGetValue(snapshot.Id, out var station))
            {
                station = new SpaceStationInstance(snapshot.Id, snapshot.DefinitionIndex, snapshot.PlanetId, snapshot.Position,
                    GameplayDefinitions.Current.SpaceStations.All[snapshot.DefinitionIndex], snapshot.LastRefreshTime);
                _stationById.Add(station.Id, station);
                _spaceStations.Add(station);
            }
            station.Runtime.Restore(snapshot.Health, snapshot.Shield, snapshot.ShieldDowntimeRemaining, snapshot.LastRefreshTime);
            station.Active = snapshot.Active;
            station.Revision = snapshot.Revision;
            if (!station.Active) _stationPool?.Suppress(station.Id);
        }
        if (baseline) PopulateTraders();
        QueueStationReconcile();
        return true;
    }

    private void QueueStationReconcile()
    {
        if (_stationReconcileQueued) return;
        if (!Engine.IsInPhysicsFrame()) { ReconcileSpaceStations(); return; }
        _stationReconcileQueued = true;
        _stationReconcileTree = IsInsideTree() ? GetTree() : (SceneTree)Engine.GetMainLoop();
        // Deferred calls can still run in a physics frame; pooling requires the idle process boundary.
        _stationReconcileTree.ProcessFrame += ReconcileSpaceStations;
    }

    private void ReconcileSpaceStations()
    {
        if (_stationReconcileTree != null)
        {
            _stationReconcileTree.ProcessFrame -= ReconcileSpaceStations;
            _stationReconcileTree = null;
        }
        _stationReconcileQueued = false;
        if (StationAssets == null || _spaceStations.Count == 0) return;
        _stationPool ??= new SpaceStationPool(this, StationAssets, _spaceStations);
        foreach (var station in _spaceStations)
        {
            if (!station.Active && _physicalStations.Contains(station.Id))
            {
                _stationPool.Release(station.Id);
                _physicalStations.Remove(station.Id);
            }
            else if (station.Active && !_physicalStations.Contains(station.Id))
            {
                _stationPool.Activate(station);
                _physicalStations.Add(station.Id);
            }
        }
    }

    internal void ClearSpaceStations()
    {
        ClearTraders();
        foreach (var ship in Ships) ship.ReleaseStationDocking();
        StationPermissionExpired = null;
        if (_stationReconcileTree != null)
        {
            _stationReconcileTree.ProcessFrame -= ReconcileSpaceStations;
            _stationReconcileTree = null;
        }
        _stationPool?.Dispose();
        _stationPool = null;
        StationAssets = null;
        _spaceStations.Clear();
        _stationById.Clear();
        _physicalStations.Clear();
        _stationReconcileQueued = false;
    }
}
