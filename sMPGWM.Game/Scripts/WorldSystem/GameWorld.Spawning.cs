using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld
{
    private AgentSpawner? _spawning;
    public AgentSpawner AgentSpawner => _spawning ??= new(this);
    private readonly HashSet<HostileShipAgent> _agents = new();
    internal event Action<ShipController>? EntityInactivated;
    public event Action<Vector2, ExplosionDefinition>? ExplosionRequested;
    internal SquadMembershipIndex SquadMembershipIndex { get; } = new();

    internal void RegisterAgent(HostileShipAgent agent)
    {
        if (!AuthoritativeItems || agent.ControlledShip is not { } ship ||
            !ReferenceEquals(ship.Agent, agent) || ship.Definition.Enemy == null ||
            !_entities.TryGetValue(ship.EntityId, out var registered) || !ReferenceEquals(registered, ship))
            throw new InvalidOperationException("Only an authoritative world can own a bound hostile agent.");
        if (_agents.Add(agent)) agent.BindingChanged += AgentBindingChanged;
        SquadMembershipIndex.Add(agent);
    }

    private void AgentBindingChanged(HostileShipAgent agent)
    {
        SquadMembershipIndex.Remove(agent);
        if (agent.ControlledShip is { } ship && ReferenceEquals(ship.Agent, agent) &&
            _entities.TryGetValue(ship.EntityId, out var registered) && ReferenceEquals(registered, ship))
            SquadMembershipIndex.Add(agent);
    }

    internal void InactivateEntity(ShipController ship)
    {
        if (!_entities.Remove(ship.EntityId)) return;
        TopologyChanged();
        EntityInactivated?.Invoke(ship);
        if (ship.Agent is { } agent) SquadMembershipIndex.Remove(agent);
        ship.Releasing -= OnShipReleasing;
        ship.Destroyed -= OnShipDestroyed;
        ship.ClearInput();
        ship.Velocity = Godot.Vector2.Zero;
        ship.Hide();
        ship.ProcessMode = Godot.Node.ProcessModeEnum.Disabled;
    }

    internal void WireEntityLifetime(ShipController ship)
    {
        ship.Releasing += OnShipReleasing;
        ship.Destroyed += OnShipDestroyed;
    }

    private void OnShipDestroyed(ShipController ship)
    {
        if (AuthoritativeItems && ship.Definition.Enemy is { } enemy)
        {
            for (var i = 0; i < enemy.Drops.Count; i++)
            {
                var drop = enemy.Drops[i];
                var direction = Vector2.FromAngle(ship.GlobalRotation + Mathf.Tau * i / enemy.Drops.Count);
                SpawnResourceLoot(drop.ItemId, drop.Quantity, ship.GlobalPosition, direction);
            }
        }
        if (ship.Definition.Presentation.Explosion is { } definition)
            ExplosionRequested?.Invoke(ship.DisplayedPosition, definition);
    }

    private void OnShipReleasing(ShipController ship)
    {
        ship.Releasing -= OnShipReleasing;
        ship.Destroyed -= OnShipDestroyed;
        ReleaseAgent(ship.Agent);
        if (_entities.TryGetValue(ship.EntityId, out var registered) && ReferenceEquals(registered, ship))
        {
            _entities.Remove(ship.EntityId);
            TopologyChanged();
        }
        if (ship.ControllingPlayer is { } player) _records.Remove(player.ControllingPeerId);
    }

    internal void ReleaseAgent(HostileShipAgent? agent)
    {
        if (agent == null) return;
        _agents.Remove(agent);
        agent.BindingChanged -= AgentBindingChanged;
        SquadMembershipIndex.Remove(agent);
        agent.Dispose();
    }
}
