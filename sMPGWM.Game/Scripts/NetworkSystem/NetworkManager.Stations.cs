using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly Dictionary<int, StationCommandHistory> _stationCommands = new();
    private readonly Dictionary<string, long> _publishedDocking = new(StringComparer.Ordinal);
    private readonly StationDockingReceiver _dockingReceiver = new();
    private readonly string?[] _removedDockingEntities = new string?[WorldTopology.MaxEntities];
    private Func<int, string?>? _resolveDockingEntity;
    private long _nextStationRequest;
    private int _pendingStationEntity;
    private long _pendingStationGeneration;
    private bool _stationRequestPending;
    private bool _hasDockingBaseline;
    public bool StationRequestPending => _stationRequestPending && GameWorld.LocalParticipant is { } owner &&
        owner.ControlGeneration == _pendingStationGeneration && owner.ControlledShip is { } ship &&
        GetNetworkEntityIndex(ship.EntityId) == _pendingStationEntity;
    public event Action<StationDockingResult>? StationRequestFinished;
    public event Action<long, long>? StationPermissionExpired;
    public event Action<long>? StationCeaseFire;

    public bool RequestStationPermission(long stationId) => stationId > 0 && SendStationCommand(0, stationId);
    public bool RequestStationLanding() => SendStationCommand(1, 0);
    public bool RequestStationLiftoff() => SendStationCommand(2, 0);
    public bool PayStationFine(long stationId) => stationId > 0 && SendStationCommand(3, stationId);

    private bool SendStationCommand(int command, long stationId)
    {
        if (_stopped || StationRequestPending || SynchronizationCoordinator == null ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner ||
            !IsHost() && (_clientJoin.Phase != ClientJoinPhase.Ready || !ItemBaselineReady) ||
            _nextStationRequest >= long.MaxValue - 1) return false;
        var entity = GetNetworkEntityIndex(ship.EntityId);
        if (entity <= 0) return false;
        var request = ++_nextStationRequest;
        _pendingStationEntity = entity;
        _pendingStationGeneration = owner.ControlGeneration;
        _stationRequestPending = true;
        using var payload = new Array { SynchronizationCoordinator.SessionWireIdentity, entity,
            owner.ControlGeneration, request, command, stationId };
        if (IsHost()) HandleStationCommand(1, payload);
        else if (RpcId(1, nameof(ReceiveStationCommand), payload) != Error.Ok)
        {
            _stationRequestPending = false;
            StationRequestFinished?.Invoke(StationDockingResult.InvalidState);
            return false;
        }
        return true;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveStationCommand(Array payload) => HandleStationCommand(Multiplayer.GetRemoteSenderId(), payload);

    private void HandleStationCommand(int peer, Array payload)
    {
        if (!IsHost() || !MovementReady(peer) || SynchronizationCoordinator == null || payload.Count != 6 ||
            payload[0].VariantType != Variant.Type.String || payload[0].AsString() != SynchronizationCoordinator.SessionWireIdentity) return;
        for (var index = 1; index < payload.Count; index++)
            if (payload[index].VariantType != Variant.Type.Int) return;
        if (payload[1].AsInt64() is <= 0 or > int.MaxValue || payload[2].AsInt64() <= 0 ||
            payload[3].AsInt64() is <= 0 or long.MaxValue || payload[4].AsInt64() is < 0 or > 3 ||
            payload[5].AsInt64() < 0) return;
        var entity = payload[1].AsInt32();
        var generation = payload[2].AsInt64();
        var request = payload[3].AsInt64();
        var command = payload[4].AsInt32();
        var station = payload[5].AsInt64();
        if (command is 0 or 3 ? station == 0 : station != 0) return;
        if (!GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlGeneration != generation ||
            owner.ControlledShip is not { } ship || ResolveNetworkEntity(entity) != ship.EntityId) return;
        if (!_stationCommands.TryGetValue(peer, out var history))
        {
            if (_stationCommands.Count >= 64) return;
            _stationCommands.Add(peer, history = new());
        }
        if (history.TryRepeat(request, entity, generation, command, station, out var result))
        { ReplyStationCommand(peer, request, entity, generation, result); return; }
        if (!history.IsNew(request)) return;
        var tick = Math.Max(0, SynchronizationCoordinator.CompletedTick);
        result = command switch
        {
            0 => GameWorld.RequestLandingPermission(ship, station, tick),
            1 => GameWorld.TryLand(ship, tick),
            2 => GameWorld.TryLiftOff(ship),
            3 => GameWorld.PayLandingFine(ship, station),
            _ => StationDockingResult.InvalidState
        };
        history.Complete(request, entity, generation, command, station, result);
        PublishStationDocking(result == StationDockingResult.LiftedOff ? entity : 0);
        ReplyStationCommand(peer, request, entity, generation, result);
    }

    private void ReplyStationCommand(int peer, long request, int entity, long generation, StationDockingResult result)
    {
        if (peer == 1) ApplyStationResult(request, entity, generation, result);
        else if (CanSendToPeer(peer))
        {
            if (result == StationDockingResult.FinePaid) SendWallet(peer);
            RpcId(peer, nameof(ReceiveStationResult), SynchronizationCoordinator!.SessionWireIdentity,
                request, entity, generation, (int)result);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveStationResult(string session, long request, int entity, long generation, int result)
    {
        if (IsHostMessage() && SynchronizationCoordinator != null && session == SynchronizationCoordinator.SessionWireIdentity &&
            Enum.IsDefined((StationDockingResult)result)) ApplyStationResult(request, entity, generation, (StationDockingResult)result);
    }

    private void ApplyStationResult(long request, int entity, long generation, StationDockingResult result)
    {
        if (!StationRequestPending || request != _nextStationRequest || entity != _pendingStationEntity ||
            generation != _pendingStationGeneration) return;
        _stationRequestPending = false;
        StationRequestFinished?.Invoke(result);
    }

    private bool SendStationDockingBaseline(int peer)
    {
        using var rows = new Array();
        foreach (var ship in GameWorld.Ships) rows.Add(StationDockingCodec.Encode(GetNetworkEntityIndex(ship.EntityId), ship.Docking));
        if (RpcId(peer, nameof(ReceiveStationDocking), SynchronizationCoordinator!.SessionWireIdentity, true, 0, rows) == Error.Ok) return true;
        RejectJoin(peer, "Station docking baseline send failed.");
        return false;
    }

    private void PublishStationDocking(int liftOffEntity = 0)
    {
        if (!IsHost() || SynchronizationCoordinator == null) return;
        PublishWorldTopology();
        Array? rows = null;
        foreach (var ship in GameWorld.Ships)
        {
            if (_publishedDocking.TryGetValue(ship.EntityId, out var revision) && revision == ship.Docking.Revision) continue;
            (rows ??= new()).Add(StationDockingCodec.Encode(GetNetworkEntityIndex(ship.EntityId), ship.Docking));
            _publishedDocking[ship.EntityId] = ship.Docking.Revision;
        }
        var removed = 0;
        foreach (var name in _publishedDocking.Keys)
            if (!GameWorld.Entities.ContainsKey(name)) _removedDockingEntities[removed++] = name;
        for (var index = 0; index < removed; index++)
        {
            _publishedDocking.Remove(_removedDockingEntities[index]!);
            _removedDockingEntities[index] = null;
        }
        if (rows == null) return;
        using (rows)
            foreach (var (peer, join) in _joins.Snapshot())
                if (join.ReceivesWorld && CanSendToPeer(peer) &&
                    RpcId(peer, nameof(ReceiveStationDocking), SynchronizationCoordinator.SessionWireIdentity, false, liftOffEntity, rows) != Error.Ok)
                    RejectJoin(peer, "Station docking update send failed.");
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveStationDocking(string session, bool baseline, int liftOffEntity, Array rows)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || !_clientJoin.HasWorld ||
            session != SynchronizationCoordinator.SessionWireIdentity) return;
        if (baseline && !_hasDockingBaseline) ReportInitialization("Network: applying initial station docking state");
        if (!_hasResourceBaseline || !_dockingReceiver.Apply(GameWorld, rows, _resolveDockingEntity ??= ResolveNetworkEntity, baseline, liftOffEntity))
        { FailSession("Invalid station docking state."); return; }
        if (baseline) _hasDockingBaseline = true;
        TryConfirmSpawnReady();
    }

    private void OnStationCeaseFire(int peer, long stationId)
    {
        if (!IsHost() || SynchronizationCoordinator == null) return;
        PublishStationDocking();
        if (peer == 1) StationCeaseFire?.Invoke(stationId);
        else if (MovementReady(peer) && CanSendToPeer(peer))
            RpcId(peer, nameof(ReceiveStationCeaseFire), SynchronizationCoordinator.SessionWireIdentity, stationId);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveStationCeaseFire(string session, long stationId)
    {
        if (!IsHostMessage() || SynchronizationCoordinator?.SessionWireIdentity != session ||
            !GameWorld.TryGetSpaceStation(stationId, out _)) return;
        StationCeaseFire?.Invoke(stationId);
    }

    private void OnStationPermissionExpired(ShipController ship, long stationId, long reservationId)
    {
        if (!IsHost() || SynchronizationCoordinator == null || ship.ControllingPlayer is not { } owner) return;
        PublishStationDocking();
        var peer = owner.ControllingPeerId;
        if (peer == 1) StationPermissionExpired?.Invoke(stationId, reservationId);
        else if (MovementReady(peer) && CanSendToPeer(peer))
            RpcId(peer, nameof(ReceiveStationPermissionExpired), SynchronizationCoordinator.SessionWireIdentity,
                GetNetworkEntityIndex(ship.EntityId), owner.ControlGeneration, stationId, reservationId, ship.Docking.Revision);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveStationPermissionExpired(string session, int entity, long generation, long stationId, long reservationId, long revision)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            stationId <= 0 || reservationId <= 0 || GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner ||
            owner.ControlGeneration != generation || ResolveNetworkEntity(entity) != ship.EntityId ||
            ship.Docking.Revision != revision || ship.Docking.ReservationId != reservationId || ship.Docking.HasPermission) return;
        StationPermissionExpired?.Invoke(stationId, reservationId);
    }

    private void ClearStationDocking()
    {
        if (GameWorld != null)
        {
            GameWorld.StationPermissionExpired -= OnStationPermissionExpired;
            GameWorld.StationCeaseFire -= OnStationCeaseFire;
        }
        _stationCommands.Clear();
        _publishedDocking.Clear();
        _stationRequestPending = false;
        _hasDockingBaseline = false;
        StationRequestFinished = null;
        StationPermissionExpired = null;
        StationCeaseFire = null;
    }
}
