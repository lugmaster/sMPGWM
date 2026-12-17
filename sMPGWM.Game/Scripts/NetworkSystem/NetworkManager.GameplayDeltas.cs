using System;
using System.Collections.Generic;
using Godot;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly Dictionary<string, GameplayDeltaState> _gameplayPublishers = new(WorldTopology.MaxEntities, StringComparer.Ordinal);
    private readonly GameplayDeltaReceiver _gameplayReceiver = new();
    private readonly Array _gameplayDeltaRows = new();
    private readonly Variant _gameplayDeltaRowsValue;
    private Func<int, string?>? _resolveGameplayEntity;
    private readonly string?[] _removedGameplayEntities = new string?[WorldTopology.MaxEntities];

    public NetworkManager() => _gameplayDeltaRowsValue = _gameplayDeltaRows;

    private void PrepareGameplayReplication(sMPGWM.Scripts.ShipSystem.ShipController ship)
    {
        if (NetworkStartupData.Role != NetworkRole.Host) return;
        if (!_gameplayPublishers.ContainsKey(ship.EntityId)) _gameplayPublishers.Add(ship.EntityId, new(GetNetworkEntityIndex));
    }

    private void PruneGameplayDeltas()
    {
        var count = 0;
        foreach (var entity in _gameplayPublishers.Keys)
            if (!GameWorld.Entities.ContainsKey(entity)) _removedGameplayEntities[count++] = entity;
        for (var i = 0; i < count; i++)
        {
            var entity = _removedGameplayEntities[i]!;
            _gameplayPublishers[entity].Dispose(); _gameplayPublishers.Remove(entity); _removedGameplayEntities[i] = null;
        }
        _gameplayReceiver.Prune(GameWorld);
    }

    private void PublishGameplayDeltas()
    {
        // Spawning clients get a fresh full snapshot immediately before JoinComplete.
        var recipients = _joins.Snapshot();
        var first = 0;
        while (first < recipients.Length && recipients[first].Value.Phase != PeerJoinPhase.Ready) first++;
        if (first == recipients.Length) return;
        _gameplayDeltaRows.Clear();
        foreach (var ship in GameWorld.Ships)
        {
            var publisher = _gameplayPublishers[ship.EntityId];
            if (publisher.PublishedRevision == ship.GameplaySyncRevision) continue;
            ship.CaptureGameplaySyncState(_gameplayCapture);
            if (publisher.Encode(GetNetworkEntityIndex(ship.EntityId), _gameplayCapture) != null) _gameplayDeltaRows.Add(publisher.RowVariant);
        }
        if (_gameplayDeltaRows.Count == 0) return;
        foreach (var (peer, join) in recipients.AsSpan(first))
        {
            if (join.Phase != PeerJoinPhase.Ready || !CanSendToPeer(peer)) continue;
            var result = RpcId(peer, MethodName.ReceiveGameplayDeltas,
                (ReadOnlySpan<Variant>)[SynchronizationCoordinator!.SessionWireIdentity, _gameplayDeltaRowsValue]);
            if (result != Error.Ok) { FailSession("Gameplay update send failed."); break; }
        }
    }

    private void SeedGameplayDeltas(GameplaySnapshotEntry[] entries)
    {
        foreach (var entry in entries)
            if (GameWorld.Entities.TryGetValue(entry.Entity, out var ship)) _gameplayReceiver.Seed(entry.Entity, ship, GetNetworkEntityIndex);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveGameplayDeltas(string session, Array rows)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.Ready || session != SynchronizationCoordinator!.SessionWireIdentity) return;
        if (!_gameplayReceiver.Apply(rows, GameWorld, AbilityRuntime.GameplayCatalogues, _resolveGameplayEntity ??= ResolveNetworkEntity))
        {
            if (_gameplayReceiver.LastApplyResult == ShipSystem.ShipSyncApplyResult.MissingBaseline) RequestFreshGameplayBaseline();
            else FailSession("Invalid gameplay update.");
        }
    }

    private ulong _lastGameplayBaselineRequest;
    private readonly Dictionary<int, ulong> _gameplayBaselineRequests = new(MovementSystem.MovementWire.MaxPlayers);

    private void RequestFreshGameplayBaseline()
    {
        var now = Time.GetTicksMsec();
        if (_lastGameplayBaselineRequest != 0 && now - _lastGameplayBaselineRequest < 1000) return;
        _lastGameplayBaselineRequest = now;
        RpcId(1, nameof(RequestGameplayBaseline), SynchronizationCoordinator!.SessionWireIdentity);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestGameplayBaseline(string session)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            !_joins.Is(peer, PeerJoinPhase.Ready) || !MovementReady(peer) || !AllowRequest(_gameplayBaselineRequests, peer, 1000)) return;
        PublishWorldTopology();
        using var baseline = GameplaySnapshot();
        RpcId(peer, nameof(ReceiveGameplay), session, baseline);
    }

    private void ClearGameplayDeltas()
    {
        _gameplayBaselineRequests.Clear();
        foreach (var publisher in _gameplayPublishers.Values) publisher.Dispose();
        _gameplayPublishers.Clear(); _gameplayReceiver.Dispose(); _gameplayDeltaRowsValue.Dispose(); _gameplayDeltaRows.Dispose();
    }
}
