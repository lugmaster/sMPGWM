using System;
using Godot;

namespace sMPGWM.Scripts.WorldSystem;

public static class UniversePopulation
{
    public static WorldPopulationDefinition AtSpawn(WorldPopulationDefinition source, Vector2 spawn)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (!spawn.IsFinite()) throw new ArgumentOutOfRangeException(nameof(spawn));
        var offset = spawn - source.Players[0].Origin;
        var players = new PlayerSpawnerDefinition[source.Players.Count];
        var agents = new AgentSpawnerDefinition[source.Agents.Count];
        for (var i = 0; i < players.Length; i++)
            players[i] = source.Players[i] with { Origin = source.Players[i].Origin + offset };
        for (var i = 0; i < agents.Length; i++)
            agents[i] = source.Agents[i] with { Position = source.Agents[i].Position + offset };
        return new WorldPopulationDefinition(source.Seed, players, agents);
    }
}
