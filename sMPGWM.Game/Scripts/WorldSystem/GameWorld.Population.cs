using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly List<(SpaceStationInstance Station, AgentSpawnerDefinition Definition, AgentSpawner Pool)> _stationSpawners = new();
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
        if (!AuthoritativeItems) return;
        foreach (var definition in station.Definition.Spawners)
        {
            var pool = new AgentSpawner(this)
            {
                Request = new HostileSpawnRequest(definition.ShipId, station.Position, 0, station.Definition.FactionId)
                    { SquadId = definition.SquadId },
                MaximumSpawnAmount = definition.MaximumPopulation,
                SpawnInterval = definition.IntervalMs,
                MinimumDistance = definition.MinimumDistance(StationAssets!.Get(station.DefinitionIndex).Radius),
                Radius = definition.Radius
            };
            _stationSpawners.Add((station, definition, pool));
        }
    }

    public void StepAgentSpawners(double delta)
    {
        if (StationSpawningPaused) return;
        foreach (var (station, _, pool) in _stationSpawners)
            pool.Step(delta, station.Active && !station.Runtime.Destroyed);
    }

    internal RestoredAgentSpawnerState[] CaptureStationSpawners()
    {
        var states = new RestoredAgentSpawnerState[_stationSpawners.Count];
        for (var i = 0; i < states.Length; i++)
        {
            var (station, definition, pool) = _stationSpawners[i];
            states[i] = pool.Capture(station.Id, definition.Id);
        }
        return states;
    }

    private void RestoreStationSpawners(RestoredAgentSpawnerState[] states, Dictionary<string, ShipController> ships)
    {
        if (states.Length != _stationSpawners.Count) throw new ArgumentException("Incorrect station spawner count.");
        var assigned = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < states.Length; i++)
        {
            var (station, definition, pool) = _stationSpawners[i];
            var state = states[i];
            if (station.Id != state.StationId || definition.Id != state.SpawnerId)
                throw new ArgumentException("Restored agent spawner does not match the station.");
            pool.Restore(state, ships, assigned);
        }
    }

    private void ClearStationSpawners()
    {
        foreach (var (_, _, pool) in _stationSpawners) pool.Clear();
        _stationSpawners.Clear();
    }

    private void ClearPopulation()
    {
        _spawning?.Clear();
        _spawning = null;
        Population = null;
    }
}
