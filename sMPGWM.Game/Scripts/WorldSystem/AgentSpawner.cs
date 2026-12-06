using System;
using System.Collections.Generic;
using Godot;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class AgentSpawner(GameWorld world)
{
    private static readonly ContextLogger Log = new(nameof(AgentSpawner));
    private readonly List<ShipController> _pool = new();
    private double _elapsed;
    public HostileSpawnRequest? Request { get; set; }
    public int MaximumSpawnAmount { get; set; } = 2;
    /// <summary>Time between spawns, in milliseconds.</summary>
    public double SpawnInterval { get; set; } = 15000;
    public float Radius { get; set; } = 100;

    public void Step(double delta)
    {
        if (!world.AuthoritativeItems) return;
        if (!double.IsFinite(delta) || delta < 0 || MaximumSpawnAmount < 0 ||
            !double.IsFinite(SpawnInterval) || SpawnInterval <= 0 || !float.IsFinite(Radius) || Radius < 0)
            throw new ArgumentOutOfRangeException(nameof(delta));
        var active = 0;
        for (var i = _pool.Count - 1; i >= 0; i--)
        {
            var ship = _pool[i];
            if (!GodotObject.IsInstanceValid(ship) || ship.IsQueuedForDeletion()) { _pool.RemoveAt(i); continue; }
            if (ship.ShipRuntime.IsAlive) { active++; continue; }
            world.InactivateEntity(ship);
        }
        if (Request == null) return;
        _elapsed = Math.Min(SpawnInterval, _elapsed + delta * 1000);
        if (active >= MaximumSpawnAmount || _elapsed < SpawnInterval || world.Entities.Count >= WorldTopology.MaxEntities) return;
        var angle = (float)Random.Shared.NextDouble() * Mathf.Tau;
        var distance = Mathf.Sqrt((float)Random.Shared.NextDouble()) * Radius;
        var request = Request with { Position = Request.Position + Vector2.FromAngle(angle) * distance };
        ShipController? recycled = null;
        foreach (var ship in _pool)
            if (!ship.ShipRuntime.IsAlive && ship.Definition.Name == request.DefinitionId) { recycled = ship; break; }
        if (recycled == null) _pool.Add(Spawn(request));
        else
        {
            recycled.AbilitySelection.Replace(request.Loadout.SelectedAbilities);
            recycled.EntityId = Guid.NewGuid().ToString("N");
            recycled.ShipRuntime.Recycle();
            recycled.ShipRuntime.SetFaction(request.Faction);
            recycled.Agent!.Recycle(request.Position, request.SquadId);
            recycled.Teleport(request.Position, request.Rotation, Vector2.Zero);
            recycled.Show();
            recycled.ProcessMode = Node.ProcessModeEnum.Inherit;
            world.PublishEntity(recycled);
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Agent recycled: entity={recycled.EntityId} definition={request.DefinitionId} faction={request.Faction}.");
        }
        _elapsed = 0;
    }

    internal void Clear()
    {
        foreach (var ship in _pool)
            if (GodotObject.IsInstanceValid(ship) && !ship.IsQueuedForDeletion())
            { ship.ReleaseResources(); ship.QueueFree(); }
        _pool.Clear();
        _elapsed = 0;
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
                request.Rotation, Vector2.Zero, world.ItemStore, true, created =>
                {
                    request.Loadout.Equip(created, created.InventoryController);
                    created.AbilitySelection.Replace(request.Loadout.SelectedAbilities);
                    created.ShipRuntime.SetFaction(request.Faction);
                    agent.AssignShip(created);
                });
            world.PublishEntity(ship);
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Agent spawned: entity={ship.EntityId} definition={request.DefinitionId} faction={request.Faction}.");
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
