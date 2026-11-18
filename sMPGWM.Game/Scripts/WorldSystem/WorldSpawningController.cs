using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class WorldSpawningController(GameWorld world)
{
    private readonly Dictionary<string, int> _progress = new(StringComparer.Ordinal);
    private bool _applying;

    public void Apply(SpawningFixture fixture)
    {
        ArgumentNullException.ThrowIfNull(fixture);
        if (!world.AuthoritativeItems || fixture.FreshSessionOnly && world.IsRestored || _applying) return;
        _progress.TryGetValue(fixture.Id, out var next);
        _applying = true;
        try
        {
            while (next < fixture.Requests.Count)
            {
                if (world.Entities.Count >= WorldTopology.MaxEntities) return;
                Spawn(fixture.Requests[next]);
                _progress[fixture.Id] = ++next;
            }
        }
        finally { _applying = false; }
    }

    public ShipController Spawn(string definition, Vector2 position, float rotation, int faction) =>
        Spawn(new HostileSpawnRequest(definition, position, rotation, faction, new AlienFighterLoadout()));

    public ShipController Spawn(HostileSpawnRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Loadout);
        if (!world.AuthoritativeItems) throw new InvalidOperationException("Host authority is required.");
        if (!request.Position.IsFinite() || !float.IsFinite(request.Rotation))
            throw new ArgumentException("Invalid spawn transform.");
        if (world.Entities.Count >= WorldTopology.MaxEntities) throw new InvalidOperationException("World entity capacity reached.");
        var definition = GameplayDefinitions.Current.Ships.GetById(request.DefinitionId);
        var agent = new HostileShipAgent(new HostileShipAgentState(request.Position,
            request.Position + new Vector2(240, 0), 0) { SquadId = request.SquadId });
        ShipController? ship = null;
        try
        {
            ship = ShipFactory.Create(definition, Guid.NewGuid().ToString("N"), request.Position,
                request.Rotation, Vector2.Zero, world.Items, true, created =>
                {
                    request.Loadout.Equip(created, created.Inventory);
                    created.Runtime.SetFaction(request.Faction);
                    agent.AssignShip(created);
                });
            world.PublishEntity(ship);
            return ship;
        }
        catch
        {
            world.ReleaseAgent(agent);
            if (ship != null && GodotObject.IsInstanceValid(ship))
            {
                if (world.Entities.ContainsKey(ship.EntityId)) world.DestroyEntity(ship.EntityId);
                ship.ReleaseResources(); ship.Free();
            }
            throw;
        }
    }
}
