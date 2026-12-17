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
        for (var i = 0; i < players.Length; i++)
            players[i] = source.Players[i] with { Origin = source.Players[i].Origin + offset };
        return new WorldPopulationDefinition(source.Seed, players, source.SpawnStationId);
    }
}
