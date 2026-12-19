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
    internal event Action<object, Vector2, ShieldSoundState>? ShieldStateChanged;
    internal event Action<Vector2>? WeaponSystemsToggled;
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
        UnwireEntityLifetime(ship);
        ship.ShipPresentation.StopEngine();
        ship.ClearInput();
        ship.Velocity = Godot.Vector2.Zero;
        ship.Hide();
        ship.ProcessMode = Godot.Node.ProcessModeEnum.Disabled;
    }

    internal void WireEntityLifetime(ShipController ship)
    {
        ship.Releasing += OnShipReleasing;
        ship.Destroyed += OnShipDestroyed;
        ship.ShipPresentation.ShieldChanged += OnShipShieldChanged;
        ship.ShipPresentation.WeaponSystemsToggled += OnWeaponSystemsToggled;
        if (ship.ShipPresentation.ShieldState == ShieldSoundState.Recharging)
            ShieldStateChanged?.Invoke(ship, ship.DisplayedPosition, ShieldSoundState.Recharging);
    }

    private void UnwireEntityLifetime(ShipController ship)
    {
        ship.Releasing -= OnShipReleasing;
        ship.Destroyed -= OnShipDestroyed;
        ship.ShipPresentation.ShieldChanged -= OnShipShieldChanged;
        ship.ShipPresentation.WeaponSystemsToggled -= OnWeaponSystemsToggled;
        if (ship.ShipPresentation.ShieldState == ShieldSoundState.Recharging)
            ShieldStateChanged?.Invoke(ship, default, ShieldSoundState.Silent);
    }

    private void OnWeaponSystemsToggled(Vector2 position) => WeaponSystemsToggled?.Invoke(position);

    private void OnShipShieldChanged(ShipController ship, ShieldSoundState previous, bool presentChanges) =>
        PresentShieldChange(ship, ship.DisplayedPosition, previous, ship.ShipPresentation.ShieldState, presentChanges);

    private void PresentShieldChange(object source, Vector2 position, ShieldSoundState previous, ShieldSoundState current,
        bool presentChanges)
    {
        if (previous == current || ShieldStateChanged == null) return;
        if (presentChanges && previous == ShieldSoundState.Up && current != ShieldSoundState.Silent)
            ShieldStateChanged(source, position, ShieldSoundState.Down);
        if (current == ShieldSoundState.Recharging)
            ShieldStateChanged(source, position, ShieldSoundState.Recharging);
        else if (presentChanges && current == ShieldSoundState.Up && previous != ShieldSoundState.Silent)
            ShieldStateChanged(source, position, ShieldSoundState.Up);
        else if (previous == ShieldSoundState.Recharging)
            ShieldStateChanged(source, position, ShieldSoundState.Silent);
    }

    internal void ResumeShieldSounds()
    {
        foreach (var ship in Ships)
            if (ship.ShipPresentation.ShieldState == ShieldSoundState.Recharging)
                ShieldStateChanged?.Invoke(ship, ship.DisplayedPosition, ShieldSoundState.Recharging);
        foreach (var station in _spaceStations)
            if (StationShieldState(station) == ShieldSoundState.Recharging)
                ShieldStateChanged?.Invoke(station, station.Position, ShieldSoundState.Recharging);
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
        UnwireEntityLifetime(ship);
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
