using System;
using System.Collections.Generic;
using Godot;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public sealed class AgentSpawner(GameWorld world)
{
    private static readonly ContextLogger Log = new(nameof(AgentSpawner));
    private readonly List<ShipController> _pool = new();
    private double _elapsed;
    private int _due;
    public HostileSpawnRequest? Request { get; set; }
    public int MaximumSpawnAmount { get; set; } = 2;
    internal int WaveSize { get; init; } = 1;
    /// <summary>Time between spawns, in milliseconds.</summary>
    public double SpawnInterval { get; set; } = 15000;
    public float Radius { get; set; } = 100;
    internal float MinimumDistance { get; init; }

    public void Step(double delta, bool enabled = true)
    {
        Advance(delta, enabled);
        SpawnDue(MaximumSpawnAmount);
    }

    internal int Advance(double delta, bool enabled)
    {
        _due = 0;
        if (!world.AuthoritativeItems) return 0;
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
        if (enabled && Request != null)
        {
            _elapsed = Math.Min(SpawnInterval, _elapsed + delta * 1000);
            if (_elapsed >= SpawnInterval) _due = Math.Min(WaveSize, MaximumSpawnAmount - active);
        }
        return active;
    }

    internal int SpawnDue(int available)
    {
        if (_due <= 0 || available <= 0 || Request == null) return 0;
        var reservedPlayerSlots = Math.Max(0, MovementWire.MaxPlayers - world.Players.Count);
        var amount = Math.Min(Math.Min(_due, available), WorldTopology.MaxEntities - reservedPlayerSlots - world.Entities.Count);
        if (amount <= 0) return 0;
        var next = 0;
        var pooled = _pool.Count;
        for (var i = 0; i < amount; i++)
        {
            ShipController? recycled = null;
            while (next < pooled)
            {
                var ship = _pool[next++];
                if (!ship.ShipRuntime.IsAlive && ship.Definition.Id == Request.DefinitionId) { recycled = ship; break; }
            }
            Launch(Request, recycled);
        }
        _due = 0;
        _elapsed = 0;
        return amount;
    }

    private void Launch(HostileSpawnRequest origin, ShipController? recycled)
    {
        var angle = (float)Random.Shared.NextDouble() * Mathf.Tau;
        var distance = MinimumDistance + Mathf.Sqrt((float)Random.Shared.NextDouble()) * Radius;
        var request = origin with { Position = origin.Position + Vector2.FromAngle(angle) * distance };
        if (recycled == null) _pool.Add(Spawn(request));
        else
        {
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
    }

    internal RestoredAgentSpawnerState Capture(long stationId, string spawnerId)
    {
        var entities = new List<string>(_pool.Count);
        foreach (var ship in _pool)
            if (GodotObject.IsInstanceValid(ship) && world.Entities.ContainsKey(ship.EntityId))
                entities.Add(ship.EntityId);
        return new(stationId, spawnerId, _elapsed, entities.ToArray());
    }

    internal void Restore(RestoredAgentSpawnerState state, Dictionary<string, ShipController> ships, HashSet<string> assigned)
    {
        if (!double.IsFinite(state.ElapsedMs) || state.ElapsedMs < 0 || state.ElapsedMs > SpawnInterval ||
            state.Entities.Length > MaximumSpawnAmount)
            throw new ArgumentException("Invalid restored agent spawner state.");
        _elapsed = state.ElapsedMs;
        foreach (var id in state.Entities)
        {
            if (!assigned.Add(id) || !ships.TryGetValue(id, out var ship) || ship.Agent == null ||
                ship.Definition.Id != Request!.DefinitionId || ship.Agent.StationId != Request.StationId ||
                ship.Agent.SquadId != Request.SquadId)
                throw new ArgumentException("Invalid restored station agent.");
            _pool.Add(ship);
        }
    }

    internal void Clear()
    {
        foreach (var ship in _pool)
            if (GodotObject.IsInstanceValid(ship) && !ship.IsQueuedForDeletion())
            { ship.ReleaseResources(); ship.QueueFree(); }
        _pool.Clear();
        _due = 0;
        _elapsed = 0;
    }

    public ShipController Spawn(string definition, Vector2 position, float rotation, int faction) =>
        Spawn(new HostileSpawnRequest(definition, position, rotation, faction));

    private static ShipDefinition GetDefinition(string id)
    {
        var definition = GameplayDefinitions.Current.Ships.GetById(id);
        if (definition.Enemy == null) throw new ArgumentException($"'{id}' is not an enemy definition.");
        return definition;
    }

    public ShipController Spawn(HostileSpawnRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!world.AuthoritativeItems) throw new InvalidOperationException("Host authority is required.");
        if (!request.Position.IsFinite() || !float.IsFinite(request.Rotation))
            throw new ArgumentException("Invalid spawn transform.");
        if (world.Entities.Count >= WorldTopology.MaxEntities) throw new InvalidOperationException("World entity capacity reached.");
        var definition = GetDefinition(request.DefinitionId);
        var agent = new HostileShipAgent(new HostileShipAgentState(request.Position,
            request.Position + new Vector2(240, 0), 0) { SquadId = request.SquadId, StationId = request.StationId });
        ShipController? ship = null;
        try
        {
            ship = ShipFactory.Create(definition, Guid.NewGuid().ToString("N"), request.Position,
                request.Rotation, Vector2.Zero, world.ItemStore, true, created =>
                {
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
