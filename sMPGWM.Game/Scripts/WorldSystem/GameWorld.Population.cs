using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private readonly List<AgentSpawner> _additionalSpawners = new();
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
        Population = new WorldPopulation(this, definition);
    }

    internal AgentSpawner AddAgentSpawner()
    {
        var spawner = new AgentSpawner(this);
        _additionalSpawners.Add(spawner);
        return spawner;
    }

    public void StepAgentSpawners(double delta)
    {
        _spawning?.Step(delta);
        foreach (var spawner in _additionalSpawners) spawner.Step(delta);
    }

    private void ClearPopulation()
    {
        _spawning?.Clear();
        _spawning = null;
        foreach (var spawner in _additionalSpawners) spawner.Clear();
        _additionalSpawners.Clear();
        Population = null;
    }
}
