using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly List<(SpaceStationInstance Station, SpawningDefinition Definition, AgentSpawner[] Pools)> _stationSpawners = new();
    internal bool StationSpawningPaused { get; set; }
    public WorldPopulation? Population { get; private set; }

    public void InstallPopulation(WorldPopulationDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!AuthoritativeItems) throw new InvalidOperationException("Only the host can install world population.");
        if (Population != null)
        {
            if (ReferenceEquals(Population.Definition, definition)) return;
            throw new InvalidOperationException("A different world population is already installed.");
        }
        Population = new WorldPopulation(definition);
    }

    private void InstallStationSpawners(SpaceStationInstance station)
    {
        if (!AuthoritativeItems || station.Definition.SpawningDefinition is not { } spawning) return;
        var pools = new AgentSpawner[spawning.Spawnings.Count];
        var radius = StationAssets!.Get(station.DefinitionIndex).Radius;
        for (var i = 0; i < pools.Length; i++)
        {
            var definition = spawning.Spawnings[i];
            pools[i] = new AgentSpawner(this)
            {
                Request = new HostileSpawnRequest(definition.ShipId, station.Position, 0, station.Definition.FactionId)
                    { SquadId = definition.SquadId, StationId = station.Id },
                WaveSize = definition.Count,
                MaximumSpawnAmount = definition.MaxSpawned,
                SpawnInterval = definition.IntervalMs,
                MinimumDistance = definition.MinimumDistance(radius),
                Radius = definition.Radius
            };
        }
        _stationSpawners.Add((station, spawning, pools));
    }

    public void StepAgentSpawners(double delta)
    {
        if (StationSpawningPaused) return;
        foreach (var (station, definition, pools) in _stationSpawners)
        {
            var enabled = station.Active && !station.Runtime.Destroyed;
            var available = definition.MaxSpawned;
            // Count all surviving ships before assigning free slots in definition order.
            foreach (var pool in pools) available -= pool.Advance(delta, enabled);
            if (!enabled) continue;
            foreach (var pool in pools)
            {
                if (available <= 0) break;
                available -= pool.SpawnDue(available);
            }
        }
    }

    private int StationSpawnerCount()
    {
        var count = 0;
        foreach (var (_, _, pools) in _stationSpawners) count += pools.Length;
        return count;
    }

    internal RestoredAgentSpawnerState[] CaptureStationSpawners()
    {
        var states = new RestoredAgentSpawnerState[StationSpawnerCount()];
        var index = 0;
        foreach (var (station, definition, pools) in _stationSpawners)
            for (var i = 0; i < pools.Length; i++)
                states[index++] = pools[i].Capture(station.Id, definition.Spawnings[i].SpawningId);
        return states;
    }

    private void RestoreStationSpawners(RestoredAgentSpawnerState[] states, Dictionary<string, ShipController> ships)
    {
        if (states.Length != StationSpawnerCount()) throw new ArgumentException("Incorrect station spawner count.");
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        var index = 0;
        foreach (var (station, definition, pools) in _stationSpawners)
        {
            var available = definition.MaxSpawned;
            for (var i = 0; i < pools.Length; i++)
            {
                var state = states[index++];
                if (station.Id != state.StationId || definition.Spawnings[i].SpawningId != state.SpawnerId)
                    throw new ArgumentException("Restored agent spawner does not match the station.");
                if (state.Entities.Length > available)
                    throw new ArgumentException("Restored agents exceed the station's MaxSpawned.");
                available -= state.Entities.Length;
                pools[i].Restore(state, ships, assigned);
            }
        }
    }

    private void ClearStationSpawners()
    {
        foreach (var (_, _, pools) in _stationSpawners)
            foreach (var pool in pools) pool.Clear();
        _stationSpawners.Clear();
    }

    private void ClearPopulation()
    {
        _spawning?.Clear();
        _spawning = null;
        Population = null;
    }
}
