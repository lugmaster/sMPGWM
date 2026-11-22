using sMPGWM.Scripts.GameplayDataSystem;
using System;
using Godot;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public static class NewWorldState
{
    public static ShipSpawnRecord CreatePlayer(int peer, PlayerStartupData startup, int spawnIndex)
    {
        if (peer <= 0) throw new ArgumentOutOfRangeException(nameof(peer));
        if (spawnIndex < 0) throw new ArgumentOutOfRangeException(nameof(spawnIndex));
        if (!GameplayDefinitions.Current.Ships.TryGetById(startup.ShipId, out _))
            throw new ArgumentException("Unknown ship: " + startup.ShipId, nameof(startup));
        return new ShipSpawnRecord(peer, Guid.NewGuid().ToString("N"), startup.ShipId,
            PlayerSpawnPolicy.Position(spawnIndex), 0, Vector2.Zero);
    }
}
