using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public static class DevelopmentWorldFixture
{
    public static PlayerSpawnerDefinition DefaultPlayerSpawner { get; } =
        new(new Vector2(640, 360), 4, 140, 0, "starter");

    public static WorldPopulationDefinition Create(bool developmentLoadout, bool agents, ulong seed)
    {
        var player = developmentLoadout ? DefaultPlayerSpawner with { LoadoutId = "development" } : DefaultPlayerSpawner;
        AgentSpawnerDefinition[] agentSpawners = agents
            ? [new("alien_fighter", new Vector2(640, 200), 0, 2, 1, "alien_fighter", 2, 15000, 100)]
            : [];
        return new WorldPopulationDefinition(seed, [player], agentSpawners);
    }
}
