using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private WorldSpawningController? _spawning;
    public WorldSpawningController Spawning => _spawning ??= new(this);
    private readonly HashSet<HostileShipAgent> _agents = new();

    internal void RegisterAgent(HostileShipAgent agent)
    {
        if (!AuthoritativeItems || agent.ControlledShip is not { } ship ||
            !ReferenceEquals(ship.Agent, agent) || !ReferenceEquals(ship.Inventory.Items, Items) ||
            !_entities.TryGetValue(ship.EntityId, out var registered) || !ReferenceEquals(registered, ship))
            throw new InvalidOperationException("Only an authoritative world can own a bound hostile agent.");
        _agents.Add(agent);
    }

    internal void WireEntityLifetime(ShipController ship) => ship.Releasing += OnShipReleasing;

    private void OnShipReleasing(ShipController ship)
    {
        ship.Releasing -= OnShipReleasing;
        ReleaseAgent(ship.Agent);
        if (_entities.TryGetValue(ship.EntityId, out var registered) && ReferenceEquals(registered, ship))
            _entities.Remove(ship.EntityId);
        if (ship.ControllingPlayer is { } player) _records.Remove(player.ControllingPeerId);
    }

    internal void ReleaseAgent(HostileShipAgent? agent)
    {
        if (agent == null) return;
        _agents.Remove(agent);
        agent.Dispose();
    }
}
