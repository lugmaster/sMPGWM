using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.GameplayDataSystem;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

public partial class GameWorld : Node
{
    private static readonly ContextLogger Log = new(nameof(GameWorld));
    public ItemStore ItemStore { get; private set; } = new();
    public bool AuthoritativeItems { get; set; }
    public ProjectileSystem.ProjectilePool Projectiles { get; } = new();
    public ILoadout? Loadout { get; set; }

    private Dictionary<int, PlayerSession> _players = new();
    private Dictionary<int, ShipSpawnRecord> _records = new();
    private int _spawnIndex;
    private Dictionary<string, ShipController> _entities = new();
    public IReadOnlyDictionary<string, ShipController> Entities => _entities;
    internal Dictionary<string, ShipController>.ValueCollection Ships => _entities.Values;
    public event Action<ShipController>? EntitySpawned;
    public long TopologyRevision { get; private set; }

    private void TopologyChanged() => TopologyRevision = checked(TopologyRevision + 1);

    private void TrackBinding(ShipController? previous, ShipController? next)
    {
        previous?.ClearInput();
    }
    private PlayerSession EnsureParticipant(int peer)
    {
        if (_players.TryGetValue(peer, out var existing)) return existing;
        var participant = new PlayerSession() { ControllingPeerId = peer };
        participant.ControlledShipChanged += TrackBinding;
        participant.BindingRevisionChanged += TopologyChanged;
        _players.Add(peer, participant);
        TopologyChanged();
        if (peer == _localPeer) SetLocalParticipant(participant);
        return participant;
    }

    private int _localPeer;
    public PlayerSession? LocalParticipant { get; private set; }
    public event Action<PlayerSession?>? LocalParticipantChanged;

    public void BindLocalPeer(int peer)
    {
        _localPeer = peer;
        SetLocalParticipant(_players.GetValueOrDefault(peer));
    }

    private void SetLocalParticipant(PlayerSession? participant)
    {
        if (ReferenceEquals(LocalParticipant, participant)) return;
        LocalParticipant = participant;
        LocalParticipantChanged?.Invoke(participant);
    }
    public IReadOnlyDictionary<int, PlayerSession> Players => _players;
    internal Dictionary<int, PlayerSession>.ValueCollection Participants => _players.Values;

    public ShipSpawnRecord ApproveSpawn(int peerId, PlayerStartupData data)
    {
        if (!PlayerStartupData.IsPlayerShip(data.ShipId)) throw new ArgumentException("Unknown player ship: " + data.ShipId);
        if (_records.TryGetValue(peerId, out var existing))
        {
            if (existing.ShipId != data.ShipId) throw new InvalidOperationException("Conflicting ship request.");
            return existing;
        }
        var record = Population?.CreatePlayer(peerId, data, _spawnIndex) ?? NewWorldState.CreatePlayer(peerId, data, _spawnIndex);
        Spawn(record, Population?.PlayerLoadout(_spawnIndex) ?? Loadout);
        _spawnIndex++;
        return record;
    }

    public void Spawn(ShipSpawnRecord record)
        => Spawn(record, Loadout);

    private void Spawn(ShipSpawnRecord record, ILoadout? loadout)
    {
        if (!PlayerStartupData.IsPlayerShip(record.ShipId)) throw new ArgumentException("Unknown player ship: " + record.ShipId);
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
                SpawnOrigin = record.Position, SpawnRotation = record.Rotation, Account = AccountForPeer(record.PeerId) };
            ship = SpawnEntity(EntitySpawnRecord.From(record), announce: false, initialize: created =>
            {
                created.ShipRuntime.SetFaction(1);
                if (AuthoritativeItems)
                {
                    loadout?.Equip(created, created.InventoryController);
                    if (loadout != null) created.AbilitySelection.Replace(loadout.SelectedAbilities);
                }
                participant.AssignShip(created);
            });
            participant.ControlledShipChanged += TrackBinding;
            participant.BindingRevisionChanged += TopologyChanged;
            _players.Add(record.PeerId, participant);
            TopologyChanged();
            _records.Add(record.PeerId, record);
            EntitySpawned?.Invoke(ship);
            if (record.PeerId == _localPeer) SetLocalParticipant(participant);
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Player ship spawned: peer={record.PeerId} ship={record.ShipId} entity={record.EntityId}.");
        }
        catch
        {
            if (_players.Remove(record.PeerId)) TopologyChanged();
            _records.Remove(record.PeerId);
            if (participant != null)
            {
                participant.AssignShip(null);
                participant.ControlledShipChanged -= TrackBinding;
                participant.BindingRevisionChanged -= TopologyChanged;
                participant.Dispose();
            }
            if (ship != null && IsInstanceValid(ship))
            {
                if (_entities.Remove(ship.EntityId)) TopologyChanged();
                ship.ReleaseResources(); ship.Free();
            }
            throw;
        }
    }

    public void Despawn(int peerId)
    {
        if (_players.Remove(peerId, out var controller))
        {
            TopologyChanged();
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Player despawned: peer={peerId} entity={controller.ControlledShip?.EntityId}.");
            if (LocalParticipant == controller) SetLocalParticipant(null);
            var ship = controller.ControlledShip;
            controller.AssignShip(null);
            if (ship != null) DestroyEntity(ship.EntityId);
            controller.ControlledShipChanged -= TrackBinding;
            controller.BindingRevisionChanged -= TopologyChanged;
            controller.Dispose();
        }
        _records.Remove(peerId);
        ReleaseAccountBinding(peerId);
    }

    internal ShipSpawnRecord CaptureConstructionRecord(int peer)
    {
        var ship = _players[peer].ControlledShip!;
        var state = ship.CaptureSpawnSyncState();
        var record = new ShipSpawnRecord(peer, state.EntityId, state.ShipId, state.Position, state.Rotation, state.Velocity);
        _records[peer] = record;
        return record;
    }


    internal void RefreshConstructionRecords()
    {
        foreach (var (peer, owner) in _players)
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
            record.Position, record.Rotation, record.Velocity, ItemStore, AuthoritativeItems, initialize);
        try
        {
            PublishEntity(ship, announce);
            return ship;
        }
        catch
        {
            if (_entities.Remove(record.EntityId)) TopologyChanged();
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
        ValidateAsteroidClearance(ship);
        if (ship.GetParent() == null) AddChild(ship);
        _entities.Add(ship.EntityId, ship);
        TopologyChanged();
        WireEntityLifetime(ship);
        if (ship.Agent is { } agent) RegisterAgent(agent);
        if (announce) EntitySpawned?.Invoke(ship);
    }

    public ShipController SpawnHostileShip(string definition, Vector2 position, float rotation, int faction) =>
        AgentSpawner.Spawn(definition, position, rotation, faction);

    public void DestroyEntity(string entity)
    {
        if (!_entities.TryGetValue(entity, out var ship)) return;
        foreach (var owner in _players.Values)
            if (owner.ControlledShip == ship) { owner.AssignShip(null); _records.Remove(owner.ControllingPeerId); }
        _entities.Remove(entity);
        TopologyChanged();
        ReleaseEntity(ship);
    }

    private void ReleaseEntity(ShipController ship)
    {
        ReleaseAgent(ship.Agent);
        if (IsInstanceValid(ship)) { ship.ReleaseResources(); ship.QueueFree(); }
    }

    public WorldTopology CaptureTopology()
    {
        var entityIds = new string[_entities.Count];
        _entities.Keys.CopyTo(entityIds, 0);
        foreach (var id in entityIds)
            if (!GodotObject.IsInstanceValid(_entities[id]) || _entities[id].IsQueuedForDeletion())
            {
                _entities.Remove(id);
                TopologyChanged();
            }
        RefreshConstructionRecords();
        var participants = new ParticipantBinding[_players.Count];
        var participantIndex = 0;
        foreach (var (peer, participant) in _players)
            participants[participantIndex++] = new(peer, participant.ControlGeneration, participant.ControlledShip?.EntityId ?? "");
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
            _players.TryGetValue(p.Peer, out var owner);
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
        foreach (var peer in _players.Keys)
            if (!peers.Contains(peer)) changed.Add(peer);
        foreach (var record in topology.Entities)
        {
            entities.Add(record.EntityId);
            if (_entities.TryGetValue(record.EntityId, out var current) && current.Definition.Name != record.ShipId)
                throw new InvalidOperationException("Conflicting entity definition.");
        }

        // Free capacity now, but keep old ships alive until their players switch directly to replacements.
        var departed = new List<ShipController>();
        foreach (var ship in _entities.Values)
            if (!entities.Contains(ship.EntityId)) departed.Add(ship);
        foreach (var ship in departed)
        {
            _entities.Remove(ship.EntityId);
            TopologyChanged();
        }
        try
        {
            foreach (var record in topology.Entities)
                if (!_entities.ContainsKey(record.EntityId)) SpawnEntity(record);
            foreach (var p in topology.Participants)
            {
                var owner = EnsureParticipant(p.Peer);
                owner.AssignShip(p.Entity == "" ? null : _entities[p.Entity]);
                owner.ApplyGeneration(p.Generation);
            }
        }
        finally
        {
            foreach (var ship in departed) ReleaseEntity(ship);
        }
        foreach (var record in topology.Entities)
            if (!controlled.Contains(record.EntityId))
            {
                var ship = _entities[record.EntityId];
                ship.ApplySpawnSyncState(record);
            }
        var currentPeers = new int[_players.Count];
        _players.Keys.CopyTo(currentPeers, 0);
        foreach (var peer in currentPeers)
            if (!peers.Contains(peer))
            {
                _players[peer].AssignShip(null);
                Despawn(peer);
            }
        _records.Clear();
        foreach (var p in topology.Participants)
            if (p.Entity != "") CaptureConstructionRecord(p.Peer);
        return changed.ToArray();
    }

    public void Clear()
    {
        Projectiles.Clear();
        ReplaceAreas([], [], 0);
        ClearPlayerAccounts();
        ClearSpaceStations();
        ClearCelestials();
        Universe = null;
        _discoveryIndex = null;
        _discoveryCandidates = Array.Empty<int>();
        ShipNeighbours.Clear();
        UniverseChunks.Update(ReadOnlySpan<Vector2>.Empty);
        ClearLoot();
        ClearAsteroids();
        ClearPopulation();
        var peers = new int[_players.Count];
        _players.Keys.CopyTo(peers, 0);
        foreach (var peerId in peers) Despawn(peerId);
        var entities = new string[_entities.Count];
        _entities.Keys.CopyTo(entities, 0);
        foreach (var entity in entities) DestroyEntity(entity);
        foreach (var agent in _agents) agent.Dispose();
        _agents.Clear();
    }

    public override void _ExitTree() => Clear();
}
