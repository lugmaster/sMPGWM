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
    internal SpaceStationPool? StationPool => _stationPool;
    private bool _stationReconcileQueued;
    private SceneTree? _stationReconcileTree;
    public IReadOnlyList<SpaceStationInstance> SpaceStations => _spaceStations;
    public PreparedSpaceStationCatalogue? StationAssets { get; private set; }

    public void GenerateSpaceStations()
    {
        if (!AuthoritativeItems || Universe == null || _spaceStations.Count != 0)
            throw new InvalidOperationException("Station generation requires a new authoritative universe.");
        var snapshots = WorldStationPopulation.Generate(Universe, Population?.Definition);
        if (!ApplySpaceStations(snapshots, true)) throw new InvalidOperationException("Invalid generated stations.");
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
            var assets = StationAssets.Get(station.DefinitionIndex);
            if (local.LengthSquared() > assets.Radius * assets.Radius) continue;
            foreach (var polygon in assets.Polygons)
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

    public DamageResult DamageSpaceStation(long id, double amount, double simulationTime) =>
        DamageSpaceStation(id, DamageRequest.Neutral(amount), simulationTime);

    private static ShieldSoundState StationShieldState(SpaceStationInstance station)
    {
        var runtime = station.Runtime;
        if (!station.Active || runtime.Destroyed || station.Definition.ShieldCapacity <= 0) return ShieldSoundState.Silent;
        if (runtime.ShieldDowntimeRemaining > 0) return ShieldSoundState.Recharging;
        return runtime.ShieldProtectionAvailable ? ShieldSoundState.Up : ShieldSoundState.Down;
    }

    internal bool TrySpendStationEnergy(SpaceStationInstance station, double cost)
    {
        if (!AuthoritativeItems || !station.Active) return false;
        var previousShield = StationShieldState(station);
        if (!station.Runtime.TrySpendEnergy(cost)) return false;
        if (cost == 0) return true;
        station.Revision = checked(station.Revision + 1);
        PresentShieldChange(station, station.Position, previousShield, StationShieldState(station), true);
        return true;
    }

    public DamageResult DamageSpaceStation(long id, DamageRequest request, double simulationTime, long attackerAccountId = 0)
    {
        if (!AuthoritativeItems || !_stationById.TryGetValue(id, out var station) || !IsSelectableSpaceStation(station)) return default;
        var previousShield = StationShieldState(station);
        var result = station.Runtime.Damage(request, simulationTime);
        PresentShieldChange(station, station.Position, previousShield, StationShieldState(station), true);
        if (result.ShieldDamage == 0 && result.HealthDamage == 0) return result;
        station.Revision = checked(station.Revision + 1);
        if (station.Runtime.Destroyed)
        {
            _crafting?.DestroyStation(id);
            if (station.Definition.Presentation.Explosion is { } explosion)
                ExplosionRequested?.Invoke(station.Position, explosion);
            ReleaseStationShips(id);
            station.Active = false;
            _stationPool?.Suppress(id);
            QueueStationReconcile();
        }
        else if (attackerAccountId > 0 && station.Definition.HasHubs) RecordStationHit(station, attackerAccountId, simulationTime);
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
            var previousShield = StationShieldState(station);
            if (active || station.Active)
            {
                var health = runtime.Health;
                var shield = runtime.Shield;
                var energy = runtime.Energy;
                var downtime = runtime.ShieldDowntimeRemaining;
                var recovery = runtime.ShieldRecoveryRestored;
                runtime.Refresh(time);
                changed |= health != runtime.Health || shield != runtime.Shield || energy != runtime.Energy ||
                    downtime != runtime.ShieldDowntimeRemaining || recovery != runtime.ShieldRecoveryRestored;
            }
            reconcile |= active != station.Active;
            station.Active = active;
            if (!changed) continue;
            station.Revision = checked(station.Revision + 1);
            PresentShieldChange(station, station.Position, previousShield, StationShieldState(station), true);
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
            if (!snapshot.FitsDefinition(definition)) return false;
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
                InstallStationSpawners(station);
            }
            if (!baseline && !station.Runtime.Destroyed && snapshot.Destroyed && station.Definition.Presentation.Explosion is { } explosion)
                ExplosionRequested?.Invoke(station.Position, explosion);
            var previousShield = StationShieldState(station);
            station.Runtime.Restore(snapshot.Health, snapshot.Shield, snapshot.Energy, snapshot.ShieldDowntimeRemaining,
                snapshot.LastRefreshTime, snapshot.ShieldRecoveryRestored);
            station.Active = snapshot.Active;
            station.Revision = snapshot.Revision;
            PresentShieldChange(station, station.Position, previousShield, StationShieldState(station), !baseline);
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
        ClearCrafting();
        ClearTraders();
        foreach (var ship in Ships) ship.ReleaseStationDocking();
        StationPermissionExpired = null;
        StationCeaseFire = null;
        _stationHits.Clear();
        if (_stationReconcileTree != null)
        {
            _stationReconcileTree.ProcessFrame -= ReconcileSpaceStations;
            _stationReconcileTree = null;
        }
        _stationPool?.Dispose();
        _stationPool = null;
        StationAssets = null;
        ClearStationSpawners();
        foreach (var station in _spaceStations)
            if (StationShieldState(station) == ShieldSoundState.Recharging)
                ShieldStateChanged?.Invoke(station, station.Position, ShieldSoundState.Silent);
        _spaceStations.Clear();
        _stationById.Clear();
        _physicalStations.Clear();
        _stationReconcileQueued = false;
    }
}
