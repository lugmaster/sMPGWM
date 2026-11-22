using sMPGWM.Scripts.GameplayDataSystem;
using System;
using Godot;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public static class NewWorldState
{
    public static ShipSpawnRecord CreatePlayer(int peer, PlayerStartupData startup, int spawnIndex)
        => CreatePlayer(peer, startup, spawnIndex, DevelopmentWorldFixture.DefaultPlayerSpawner);

    public static ShipSpawnRecord CreatePlayer(int peer, PlayerStartupData startup, int spawnIndex,
        PlayerSpawnerDefinition spawner)
    {
        ArgumentNullException.ThrowIfNull(spawner);
        if (peer <= 0) throw new ArgumentOutOfRangeException(nameof(peer));
        if (spawnIndex < 0) throw new ArgumentOutOfRangeException(nameof(spawnIndex));
        if (!GameplayDefinitions.Current.Ships.TryGetById(startup.ShipId, out _))
            throw new ArgumentException("Unknown ship: " + startup.ShipId, nameof(startup));
        return new ShipSpawnRecord(peer, Guid.NewGuid().ToString("N"), startup.ShipId,
            spawner.Position(spawnIndex), spawner.Rotation, Vector2.Zero);
    }
}
