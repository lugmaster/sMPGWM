using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly Dictionary<long, long> _publishedMining = new();
    private readonly Dictionary<long, long> _publishedLoot = new();
    private readonly Dictionary<long, long> _receivedLoot = new();
    private readonly List<AsteroidMiningSnapshot> _miningChanges = new();
    private readonly List<WorldLootSnapshot> _lootChanges = new();
    private readonly List<long> _lootRemoved = new();
    private readonly HashSet<long> _currentLoot = new();
    private readonly List<AsteroidMiningSnapshot> _incomingMining = new();
    private readonly List<WorldLootSnapshot> _incomingLoot = new();
    private readonly List<long> _incomingRemoved = new();
    private readonly Dictionary<long, AsteroidMiningSnapshot> _pendingMining = new();
    private readonly WorldResourceBatchCursor _resourceCursor = new();
    private long _resourceBatch, _publishedLootRevision = -1;
    private bool _hasResourceBaseline;

    private bool SendWorldResourceBaseline(int peer)
    {
        var mining = GameWorld.CaptureAsteroidMining();
        var loot = GameWorld.Loot.Capture();
        return SendWorldResources(peer, checked(++_resourceBatch), true, mining, loot, System.Array.Empty<long>());
    }

    private bool SendWorldResources(int peer, long batch, bool baseline, IReadOnlyList<AsteroidMiningSnapshot> mining,
        IReadOnlyList<WorldLootSnapshot> loot, IReadOnlyList<long> removed)
    {
        var rows = Math.Max(mining.Count, Math.Max(loot.Count, removed.Count));
        var chunks = Math.Max(1, (rows + WorldResourceCodec.RowsPerChunk - 1) / WorldResourceCodec.RowsPerChunk);
        for (var i = 0; i < chunks; i++)
        {
            using var packet = WorldResourceCodec.Encode(SynchronizationCoordinator!.SessionWireIdentity, batch, baseline,
                i, chunks, mining, loot, removed);
            if (RpcId(peer, nameof(ReceiveWorldResources), packet) == Error.Ok) continue;
            RejectJoin(peer, "World resource state send failed.");
            return false;
        }
        return true;
    }

    private void PublishWorldResources()
    {
        if (!IsHost() || SynchronizationCoordinator == null) return;
        _miningChanges.Clear();
        _lootChanges.Clear();
        _lootRemoved.Clear();
        foreach (var pair in GameWorld.AsteroidMiningStates)
        {
            var state = pair.Value.Snapshot;
            if (_publishedMining.TryGetValue(state.Id, out var revision) && revision == state.Revision) continue;
            _miningChanges.Add(state);
            _publishedMining[state.Id] = state.Revision;
        }
        if (_publishedLootRevision != GameWorld.Loot.Revision)
        {
            _currentLoot.Clear();
            foreach (var drop in GameWorld.Loot.Drops)
            {
                _currentLoot.Add(drop.Id);
                if (_publishedLoot.TryGetValue(drop.Id, out var revision) && revision == drop.Revision) continue;
                _lootChanges.Add(drop.Capture(GameWorld.ItemStore));
                _publishedLoot[drop.Id] = drop.Revision;
            }
            foreach (var id in _publishedLoot.Keys)
                if (!_currentLoot.Contains(id)) _lootRemoved.Add(id);
            foreach (var id in _lootRemoved) _publishedLoot.Remove(id);
            _publishedLootRevision = GameWorld.Loot.Revision;
        }
        if (_miningChanges.Count == 0 && _lootChanges.Count == 0 && _lootRemoved.Count == 0) return;
        var batch = checked(++_resourceBatch);
        foreach (var (peer, join) in _joins.Snapshot())
            if (join.Phase is PeerJoinPhase.Spawning or PeerJoinPhase.Ready && CanSendToPeer(peer))
                SendWorldResources(peer, batch, false, _miningChanges, _lootChanges, _lootRemoved);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveWorldResources(Godot.Collections.Array payload)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || !_clientJoin.HasWorld) return;
        // Old-session traffic is harmless, including packets from a previous join attempt.
        if (payload.Count > 1 && payload[1].VariantType == Variant.Type.String &&
            payload[1].AsString() != SynchronizationCoordinator.SessionWireIdentity) return;
        if (!WorldResourceCodec.TryDecode(payload, SynchronizationCoordinator.SessionWireIdentity, out var packet))
        { FailSession("Invalid world resource packet."); return; }
        var admission = _resourceCursor.Admit(packet.Batch, packet.Baseline, packet.Index, packet.Chunks);
        if (admission == WorldResourceAdmission.Ignored) return;
        if (admission == WorldResourceAdmission.Rejected)
        { FailSession("Inconsistent world resource chunks."); return; }
        if (packet.Index == 0)
        {
            _incomingMining.Clear(); _incomingLoot.Clear(); _incomingRemoved.Clear();
        }
        _incomingMining.AddRange(packet.Asteroids);
        _incomingLoot.AddRange(packet.Loot);
        _incomingRemoved.AddRange(packet.Removed);
        if (admission != WorldResourceAdmission.Complete) return;
        try
        {
            if (!ApplyWorldResources(packet.Baseline)) { FailSession("Invalid world resource state."); return; }
        }
        catch (Exception error) { FailSession("World resource state failed: " + error.Message); return; }
        if (packet.Baseline)
        {
            _hasResourceBaseline = true;
            QueueAsteroidInstallation();
        }
        TryConfirmSpawnReady();
    }

    private bool ApplyWorldResources(bool baseline)
    {
        if (!baseline && !_hasResourceBaseline || _incomingMining.Count > AsteroidBaselineProtocol.MaxInstances ||
            _incomingLoot.Count > WorldResourceCodec.MaxDrops) return false;
        var miningIds = new HashSet<long>();
        foreach (var state in _incomingMining)
        {
            if (!miningIds.Add(state.Id)) return false;
            if (_pendingMining.TryGetValue(state.Id, out var old) &&
                (state.Generation < old.Generation || state.Revision <= old.Revision)) continue;
            _pendingMining[state.Id] = state;
        }
        var ids = new HashSet<long>();
        foreach (var row in _incomingLoot) if (!ids.Add(row.Id)) return false;
        foreach (var id in _incomingRemoved) if (!ids.Add(id)) return false;
        if (baseline)
        {
            if (!GameWorld.Loot.ApplySnapshot(_incomingLoot)) return false;
            _receivedLoot.Clear();
            foreach (var row in _incomingLoot) _receivedLoot[row.Id] = row.Revision;
        }
        else
        {
            for (var i = _incomingLoot.Count - 1; i >= 0; i--)
                if (_receivedLoot.TryGetValue(_incomingLoot[i].Id, out var previous) && _incomingLoot[i].Revision <= previous)
                    _incomingLoot.RemoveAt(i);
            if (_incomingLoot.Count > 0 || _incomingRemoved.Count > 0)
                if (!GameWorld.Loot.ApplyChanges(_incomingLoot, _incomingRemoved)) return false;
            foreach (var row in _incomingLoot) _receivedLoot[row.Id] = row.Revision;
            // Keep removal tombstones until the session ends; identities are never reused.
            foreach (var id in _incomingRemoved) _receivedLoot[id] = long.MaxValue;
        }
        return ApplyPendingMining(baseline);
    }

    private bool ApplyPendingMining(bool baseline)
    {
        if (_hasAsteroidBaseline)
            return _incomingMining.Count == 0 && !baseline || GameWorld.ApplyAsteroidMiningStates(_incomingMining.ToArray(), baseline);
        var states = new AsteroidMiningSnapshot[_pendingMining.Count];
        _pendingMining.Values.CopyTo(states, 0);
        return GameWorld.ApplyAsteroidMiningStates(states, baseline || !_hasAsteroidBaseline);
    }

    private void ClearWorldResources()
    {
        _publishedMining.Clear(); _publishedLoot.Clear(); _receivedLoot.Clear(); _pendingMining.Clear();
        _miningChanges.Clear(); _lootChanges.Clear(); _lootRemoved.Clear(); _currentLoot.Clear();
        _incomingMining.Clear(); _incomingLoot.Clear(); _incomingRemoved.Clear();
        _resourceBatch = 0;
        _resourceCursor.Reset();
        _publishedLootRevision = -1;
        _hasResourceBaseline = false;
    }
}
