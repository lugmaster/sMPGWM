using System;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    internal bool RequestRespawn(int peer, string entity, long generation)
    {
        if (!AuthoritativeItems || !_players.TryGetValue(peer, out var owner) ||
            owner.ControlGeneration != generation || owner.ControlledShip is not { } ship ||
            ship.EntityId != entity || ship.ShipRuntime.IsAlive) return false;
        owner.RespawnRequested = true;
        return true;
    }

    internal void StepPlayerRespawns(long tick, Func<int, bool> ready)
    {
        if (!AuthoritativeItems) return;
        foreach (var owner in _players.Values)
        {
            if (owner.ControlledShip is not { } ship) continue;
            if (ship.ShipRuntime.IsAlive)
            {
                owner.RespawnDeadlineTick = -1;
                owner.RespawnRequested = false;
                continue;
            }
            if (owner.RespawnDeadlineTick < 0)
                owner.RespawnDeadlineTick = checked(tick + SimulationTiming.MillisecondsToTicks(GameConfig.RespawnInterval));
            if (!ready(owner.ControllingPeerId) || !owner.RespawnRequested && tick < owner.RespawnDeadlineTick) continue;

            owner.BeginRespawn();
            // A new network identity isolates replicas and queued commands from the previous life.
            _entities.Remove(ship.EntityId);
            ship.EntityId = Guid.NewGuid().ToString("N");
            ship.ResetForRespawn(owner.SpawnOrigin, owner.SpawnRotation);
            _entities.Add(ship.EntityId, ship);
            owner.CompleteRespawn();
            CaptureConstructionRecord(owner.ControllingPeerId);
            EntitySpawned?.Invoke(ship);
        }
    }
}
