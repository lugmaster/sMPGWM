using sMPGWM.Scripts.GameplayDataSystem;
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.PlayerControllerSystem;
using sMPGWM.Scripts.ShipSystem;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld : Node
{
    public ItemStore Items { get; private set; } = new();
    public bool AuthoritativeItems { get; set; }
    public ILoadout? Loadout { get; set; }

    private Dictionary<int, PlayerSession> _controllers = new();
    private Dictionary<int, ShipSpawnRecord> _records = new();
    private int _spawnIndex;
    private Dictionary<string, ShipController> _entities = new();
    public IReadOnlyDictionary<string, ShipController> Entities => _entities;
    internal Dictionary<string, ShipController>.ValueCollection Ships => _entities.Values;
    public event Action<ShipController>? EntitySpawned;

    private void TrackBinding(ShipController? previous, ShipController? next)
    {
        previous?.ClearInput();
    }
    private PlayerSession EnsureParticipant(int peer)
    {
        if (_controllers.TryGetValue(peer, out var existing)) return existing;
        var participant = new PlayerSession() { ControllingPeerId = peer };
        participant.ControlledShipChanged += TrackBinding;
        _controllers.Add(peer, participant);
        if (IsInsideTree() && peer == Multiplayer.GetUniqueId()) LocalPlayer?.BindParticipant(participant);
        return participant;
    }

    public PlayerController? LocalPlayer { get; set; }
    public IReadOnlyDictionary<int, PlayerSession> Players => _controllers;
    internal Dictionary<int, PlayerSession>.ValueCollection Participants => _controllers.Values;

    public ShipSpawnRecord ApproveSpawn(int peerId, PlayerStartupData data)
    {
        if (!GameplayDefinitions.Current.Ships.TryGetById(data.ShipId, out _)) throw new ArgumentException("Unknown ship: " + data.ShipId);
        if (_records.TryGetValue(peerId, out var existing))
        {
            if (existing.ShipId != data.ShipId) throw new InvalidOperationException("Conflicting ship request.");
            return existing;
        }
        var record = NewWorldState.CreatePlayer(peerId, data, _spawnIndex);
        Spawn(record);
        _spawnIndex++;
        return record;
    }

    public void Spawn(ShipSpawnRecord record)
    {
        if (_records.TryGetValue(record.PeerId, out var existing))
        {
            if (existing != record) throw new InvalidOperationException("Conflicting spawn record.");
            return;
        }
        foreach (var known in _records.Values)
            if (known.EntityId == record.EntityId) throw new InvalidOperationException("Duplicate ship entity ID.");
        PlayerSession? participant = null;
        ShipController? ship = null;
        try
        {
            participant = new PlayerSession() { ControllingPeerId = record.PeerId,
                SpawnOrigin = record.Position, SpawnRotation = record.Rotation };
            ship = SpawnEntity(EntitySpawnRecord.From(record), announce: false, initialize: created =>
            {
                created.Runtime.SetFaction(1);
                if (AuthoritativeItems)
                {
                    Loadout?.Equip(created, created.Inventory);
                }
                participant.AssignShip(created);
            });
            participant.ControlledShipChanged += TrackBinding;
            _controllers.Add(record.PeerId, participant);
            _records.Add(record.PeerId, record);
            EntitySpawned?.Invoke(ship);
            if (IsInsideTree() && record.PeerId == Multiplayer.GetUniqueId()) LocalPlayer?.BindParticipant(participant);
            Logger.Info($"NET spawn peer={record.PeerId} ship={record.ShipId} entity={record.EntityId}");
        }
        catch
        {
            _controllers.Remove(record.PeerId); _records.Remove(record.PeerId);
            if (participant != null)
            {
                participant.AssignShip(null);
                participant.ControlledShipChanged -= TrackBinding;
                participant.Dispose();
            }
            if (ship != null && IsInstanceValid(ship)) { _entities.Remove(ship.EntityId); ship.ReleaseResources(); ship.Free(); }
            throw;
        }
    }

    public void Despawn(int peerId)
    {
        if (_controllers.Remove(peerId, out var controller))
        {
            if (LocalPlayer?.Participant == controller) LocalPlayer.UnbindParticipant();
            var ship = controller.ControlledShip;
            controller.AssignShip(null);
            if (ship != null) DestroyEntity(ship.EntityId);
            controller.ControlledShipChanged -= TrackBinding;
            controller.Dispose();
        }
        _records.Remove(peerId);
    }

    internal ShipSpawnRecord CaptureConstructionRecord(int peer)
    {
        var ship = _controllers[peer].ControlledShip!;
        var state = ship.CaptureSpawnSyncState();
        var record = new ShipSpawnRecord(peer, state.EntityId, state.ShipId, state.Position, state.Rotation, state.Velocity);
        _records[peer] = record;
        return record;
    }


    internal void RefreshConstructionRecords()
    {
        foreach (var (peer, owner) in _controllers)
        {
            if (owner.ControlledShip == null) _records.Remove(peer);
            else if (!_records.TryGetValue(peer, out var record) || record.EntityId != owner.ControlledShip.EntityId)
                CaptureConstructionRecord(peer);
        }
    }

    /// <summary>Creates a world-owned ship without requiring a player connection.</summary>
    public ShipController SpawnEntity(EntitySpawnRecord record) => SpawnEntity(record, announce: true);

    private ShipController SpawnEntity(EntitySpawnRecord record, bool announce, Action<ShipController>? initialize = null)
    {
        if (_entities.ContainsKey(record.EntityId)) throw new InvalidOperationException("Duplicate entity ID.");
        if (_entities.Count >= WorldTopology.MaxEntities) throw new InvalidOperationException("World entity capacity reached.");
        var ship = ShipFactory.Create(GameplayDefinitions.Current.Ships.GetById(record.ShipId), record.EntityId,
            record.Position, record.Rotation, record.Velocity, Items, AuthoritativeItems, initialize);
        try
        {
            PublishEntity(ship, announce);
            return ship;
        }
        catch
        {
            _entities.Remove(record.EntityId);
            ship.ControllingPlayer?.AssignShip(null);
            ship.Agent?.AssignShip(null);
            ship.ReleaseResources(); ship.Free();
            throw;
        }
    }

    internal void PublishEntity(ShipController ship, bool announce = true)
    {
        if (_entities.ContainsKey(ship.EntityId)) throw new InvalidOperationException("Duplicate entity ID.");
        if (_entities.Count >= WorldTopology.MaxEntities) throw new InvalidOperationException("World entity capacity reached.");
        if (ship.GetParent() == null) AddChild(ship);
        _entities.Add(ship.EntityId, ship);
        WireEntityLifetime(ship);
        if (ship.Agent is { } agent) RegisterAgent(agent);
        if (announce) EntitySpawned?.Invoke(ship);
    }

    public ShipController SpawnHostileShip(string definition, Vector2 position, float rotation, int faction) =>
        Spawning.Spawn(definition, position, rotation, faction);

    public void DestroyEntity(string entity)
    {
        if (!_entities.TryGetValue(entity, out var ship)) return;
        foreach (var owner in _controllers.Values)
            if (owner.ControlledShip == ship) { owner.AssignShip(null); _records.Remove(owner.ControllingPeerId); }
        _entities.Remove(entity);
        ReleaseAgent(ship.Agent);
        if (IsInstanceValid(ship)) { ship.ReleaseResources(); ship.QueueFree(); }
    }

    internal bool HasSameTopology(WorldTopology topology)
    {
        if (topology.Participants.Length != _controllers.Count || topology.Entities.Length != _entities.Count) return false;
        foreach (var binding in topology.Participants)
            if (!_controllers.TryGetValue(binding.Peer, out var owner) || owner.ControlGeneration != binding.Generation ||
                (owner.ControlledShip?.EntityId ?? "") != binding.Entity) return false;
        foreach (var record in topology.Entities)
            if (!_entities.TryGetValue(record.EntityId, out var ship) ||
                !GodotObject.IsInstanceValid(ship) || ship.IsQueuedForDeletion()) return false;
        return true;
    }

    public WorldTopology CaptureTopology()
    {
        foreach (var id in _entities.Keys.ToArray())
            if (!GodotObject.IsInstanceValid(_entities[id]) || _entities[id].IsQueuedForDeletion()) _entities.Remove(id);
        RefreshConstructionRecords();
        var participants = _controllers.Select(p => new ParticipantBinding(p.Key, p.Value.ControlGeneration,
            p.Value.ControlledShip?.EntityId ?? "")).ToArray();
        var entities = new EntitySpawnRecord[_entities.Count];
        var entityIndex = 0;
        foreach (var ship in _entities.Values) entities[entityIndex++] = ship.CaptureSpawnSyncState();
        var topology = new WorldTopology(participants, entities);
        if (!topology.IsValid()) throw new InvalidOperationException("Invalid world topology.");
        return topology;
    }

    public int[] ApplyTopology(WorldTopology topology)
    {
        if (!topology.IsValid()) throw new InvalidOperationException("Invalid world topology.");
        var peers = new HashSet<int>();
        var entities = new HashSet<string>(StringComparer.Ordinal);
        var controlled = new HashSet<string>(StringComparer.Ordinal);
        var changed = new List<int>();
        foreach (var p in topology.Participants)
        {
            peers.Add(p.Peer);
            _controllers.TryGetValue(p.Peer, out var owner);
            if (owner != null)
            {
                var current = owner.ControlledShip?.EntityId ?? "";
                if (p.Generation < owner.ControlGeneration || p.Generation == owner.ControlGeneration && p.Entity != current)
                    throw new InvalidOperationException("Stale control topology.");
            }
            if (p.Entity != "")
                controlled.Add(p.Entity);
            if (owner == null || owner.ControlGeneration != p.Generation || (owner.ControlledShip?.EntityId ?? "") != p.Entity)
                changed.Add(p.Peer);
        }
        foreach (var peer in _controllers.Keys)
            if (!peers.Contains(peer)) changed.Add(peer);
        foreach (var record in topology.Entities)
        {
            entities.Add(record.EntityId);
            if (_entities.ContainsKey(record.EntityId)) continue;
            SpawnEntity(record);
        }
        foreach (var p in topology.Participants)
        {
            var owner = EnsureParticipant(p.Peer);
            owner.AssignShip(p.Entity == "" ? null : _entities[p.Entity]);
            owner.ApplyGeneration(p.Generation);
        }
        foreach (var record in topology.Entities)
            if (!controlled.Contains(record.EntityId))
            {
                var ship = _entities[record.EntityId];
                ship.ApplySpawnSyncState(record);
            }
        foreach (var peer in _controllers.Keys.ToArray())
            if (!peers.Contains(peer))
            {
                _controllers[peer].AssignShip(null);
                Despawn(peer);
            }
        foreach (var entity in _entities.Keys.ToArray())
            if (!entities.Contains(entity)) DestroyEntity(entity);
        _records.Clear();
        foreach (var p in topology.Participants)
            if (p.Entity != "") CaptureConstructionRecord(p.Peer);
        return changed.ToArray();
    }

    public void Clear()
    {
        _spawning?.Clear();
        foreach (var peerId in new List<int>(_controllers.Keys)) Despawn(peerId);
        foreach (var entity in _entities.Keys.ToArray()) DestroyEntity(entity);
        foreach (var agent in _agents) agent.Dispose();
        _agents.Clear();
    }

    public override void _ExitTree() => Clear();
}
