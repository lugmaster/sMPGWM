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

    public static WorldPopulationDefinition Create(bool developmentLoadout, bool agents, bool asteroids,
        AsteroidCatalogue catalogue, IReadOnlyList<ShipDefinition> supportedShips, ulong seed)
    {
        var player = developmentLoadout
            ? DefaultPlayerSpawner with { LoadoutId = "development" }
            : DefaultPlayerSpawner;
        AgentSpawnerDefinition[] agentSpawners = agents
            ? [new("alien_fighter", new Vector2(640, 200), 0, 2, 1, "alien_fighter", 2, 15000, 100)]
            : [];
        return new WorldPopulationDefinition(seed, [player], agentSpawners,
            asteroids ? CreateAsteroidSpawners(catalogue, supportedShips) : []);
    }

    public static AsteroidSpawnerDefinition[] CreateAsteroidSpawners(AsteroidCatalogue catalogue,
        IReadOnlyList<ShipDefinition> supportedShips)
    {
        const int corridorMargin = 128;
        const int fieldGap = 128;
        var reach = DevelopmentResourceFixture.MaximumShipReach(supportedShips);
        var player = DefaultPlayerSpawner;
        var left = WorldPopulation.FindAsteroidPreset(catalogue, "development_resources");
        var right = WorldPopulation.FindAsteroidPreset(catalogue, "development_resources_green_b");
        var maxColumnX = player.Origin.X + (player.Columns - 1) * player.Spacing;
        return
        [
            new(1, left.Id, new Vector2(MathF.BitDecrement((float)(player.Origin.X - reach - corridorMargin - fieldGap - left.Radius)), player.Origin.Y)),
            new(2, right.Id, new Vector2(MathF.BitIncrement((float)(maxColumnX + reach + corridorMargin + fieldGap + right.Radius)), player.Origin.Y))
        ];
    }
}
