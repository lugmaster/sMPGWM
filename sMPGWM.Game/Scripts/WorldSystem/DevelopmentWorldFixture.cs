using Godot;

namespace sMPGWM.Scripts.WorldSystem;

public static class DevelopmentWorldFixture
{
    public static PlayerSpawnerDefinition DefaultPlayerSpawner { get; } =
        new(new Vector2(640, 360), 4, 140, 0, "starter");

    public static WorldPopulationDefinition Create(bool developmentLoadout, bool includePirateStation, ulong seed)
    {
        var player = developmentLoadout ? DefaultPlayerSpawner with { LoadoutId = "development" } : DefaultPlayerSpawner;
        return new WorldPopulationDefinition(seed, [player], includePirateStation ? "pirate_station_t1" : null);
    }
}
