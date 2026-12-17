using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class WorldPopulationDefinition
{
    public ulong Seed { get; }
    public IReadOnlyList<PlayerSpawnerDefinition> Players { get; }
    public string? SpawnStationId { get; }

    public WorldPopulationDefinition(ulong seed, PlayerSpawnerDefinition[] players, string? spawnStationId = null)
    {
        ArgumentNullException.ThrowIfNull(players);
        if (players.Length == 0) throw new ArgumentException("At least one player spawner is required.");
        foreach (var player in players)
        {
            ArgumentNullException.ThrowIfNull(player);
            player.Validate();
        }
        Seed = seed;
        Players = Array.AsReadOnly((PlayerSpawnerDefinition[])players.Clone());
        SpawnStationId = spawnStationId;
    }
}
