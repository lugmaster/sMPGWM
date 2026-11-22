using System;
using System.Collections.Generic;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class WorldPopulationDefinition
{
    public ulong Seed { get; }
    public IReadOnlyList<PlayerSpawnerDefinition> Players { get; }
    public IReadOnlyList<AgentSpawnerDefinition> Agents { get; }
    public IReadOnlyList<AsteroidSpawnerDefinition> Asteroids { get; }

    public WorldPopulationDefinition(ulong seed, PlayerSpawnerDefinition[] players,
        AgentSpawnerDefinition[] agents, AsteroidSpawnerDefinition[] asteroids)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(agents);
        ArgumentNullException.ThrowIfNull(asteroids);
        if (players.Length == 0) throw new ArgumentException("At least one player spawner is required.");
        foreach (var player in players)
        {
            ArgumentNullException.ThrowIfNull(player);
            player.Validate();
        }
        foreach (var agent in agents)
        {
            ArgumentNullException.ThrowIfNull(agent);
            if (string.IsNullOrWhiteSpace(agent.ShipId) || string.IsNullOrWhiteSpace(agent.LoadoutId) ||
                !agent.Position.IsFinite() ||
                !float.IsFinite(agent.Rotation) || agent.MaximumPopulation < 0 ||
                !double.IsFinite(agent.IntervalMs) || agent.IntervalMs <= 0 ||
                !float.IsFinite(agent.Radius) || agent.Radius < 0)
                throw new ArgumentException("Invalid agent spawner.");
        }
        var fieldIds = new HashSet<int>();
        foreach (var asteroid in asteroids)
        {
            ArgumentNullException.ThrowIfNull(asteroid);
            if (asteroid.FieldId <= 0 || !fieldIds.Add(asteroid.FieldId) ||
                string.IsNullOrWhiteSpace(asteroid.PresetId) || !asteroid.Position.IsFinite())
                throw new ArgumentException("Invalid asteroid spawner.");
        }
        Seed = seed;
        Players = Array.AsReadOnly((PlayerSpawnerDefinition[])players.Clone());
        Agents = Array.AsReadOnly((AgentSpawnerDefinition[])agents.Clone());
        Asteroids = Array.AsReadOnly((AsteroidSpawnerDefinition[])asteroids.Clone());
    }
}
