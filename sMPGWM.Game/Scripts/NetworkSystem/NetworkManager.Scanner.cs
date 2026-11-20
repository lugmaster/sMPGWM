using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private sealed class ScanSubscription
    {
        internal long Identity;
        internal long Generation;
        internal int ObserverIndex;
        internal int TargetIndex;
        internal ShipController? Observer;
        internal ShipController? Target;
        internal long SentRevision;
        internal readonly ScannerSummaryService Service = new();
    }

    private readonly Dictionary<int, ScanSubscription> _scanSubscriptions = new();
    private readonly Dictionary<int, ulong> _scanRequestTimes = new();
    private readonly ScannerSummaryService _localScanService = new();
    private ShipController? _scanTarget;
    private ShipController? _scanObserver;
    private long _scanGeneration;
    private long _scanIdentity;
    private bool _scanRequestPending;
    private ulong _lastScanSend;
    public ScannerSummary? ScanSummary { get; private set; }

    public void UpdateScanTarget(ShipController? target)
    {
        if (_stopped) return;
        var owner = World.LocalPlayer?.Participant;
        var observer = owner?.ControlledShip;
        if (observer == null || target != null && !ValidScanPair(observer, target)) target = null;
        var generation = owner?.ControlGeneration ?? 0;
        if (!ReferenceEquals(_scanTarget, target) || !ReferenceEquals(_scanObserver, observer) || generation != _scanGeneration)
        {
            _scanTarget = target;
            _scanObserver = observer;
            _scanGeneration = generation;
            checked { _scanIdentity++; }
            ScanSummary = null;
            _localScanService.Clear();
            _scanRequestPending = true;
            _lastScanSend = 0;
        }
        if (IsHost())
        {
            ScanSummary = target == null ? null : _localScanService.GetSummary(target);
            _scanRequestPending = false;
            return;
        }
        FlushScanRequest();
    }

    private bool ValidScanPair(ShipController observer, ShipController target) =>
        World.Entities.TryGetValue(observer.EntityId, out var currentObserver) && ReferenceEquals(currentObserver, observer) &&
        World.Entities.TryGetValue(target.EntityId, out var currentTarget) && ReferenceEquals(currentTarget, target) &&
        ShipSensorController.CanScan(observer, target);

    private void FlushScanRequest()
    {
        if (!_scanRequestPending || _scanObserver == null || Synchronization == null ||
            _clientJoin.Phase != ClientJoinPhase.Ready || !ItemBaselineReady) return;
        var now = Time.GetTicksMsec();
        if (_lastScanSend != 0 && now - _lastScanSend < 100) return;
        var observer = GetWeaponEntityIndex(_scanObserver.EntityId);
        var target = _scanTarget == null ? 0 : GetWeaponEntityIndex(_scanTarget.EntityId);
        if (observer <= 0 || _scanTarget != null && target <= 0) return;
        _lastScanSend = now;
        if (RpcId(1, nameof(SubscribeScan), Synchronization.SessionWireIdentity, observer, _scanGeneration,
                _scanIdentity, target) != Error.Ok) FailSession("Scanner subscription send failed.");
        if (target == 0) _scanRequestPending = false;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SubscribeScan(string session, int observerIndex, long generation, long identity, int targetIndex)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || Synchronization == null || session != Synchronization.SessionWireIdentity || !MovementReady(peer) ||
            identity <= 0 || targetIndex < 0 || !World.Players.TryGetValue(peer, out var owner) ||
            owner.ControlGeneration != generation || owner.ControlledShip is not { } observer ||
            observerIndex <= 0 || ResolveNetworkEntity(observerIndex) != observer.EntityId) return;
        if (!_scanSubscriptions.TryGetValue(peer, out var subscription))
            _scanSubscriptions.Add(peer, subscription = new());
        if (identity < subscription.Identity) return;
        if (targetIndex != 0 && !AllowRequest(_scanRequestTimes, peer, 30)) return;
        subscription.Identity = identity;
        subscription.Generation = generation;
        subscription.ObserverIndex = observerIndex;
        subscription.TargetIndex = targetIndex;
        subscription.Observer = observer;
        subscription.Target = null;
        subscription.SentRevision = 0;
        subscription.Service.Clear();
        if (targetIndex == 0) return;
        if (ResolveNetworkEntity(targetIndex) is { } entity && World.Entities.TryGetValue(entity, out var target) &&
            ValidScanPair(observer, target)) subscription.Target = target;
        PublishScan(peer, subscription);
    }

    private void PublishScannerSummaries()
    {
        foreach (var (peer, subscription) in _scanSubscriptions)
        {
            if (subscription.Target == null) continue;
            if (!MovementReady(peer) || !CanSendToPeer(peer))
            {
                subscription.Target = null;
                subscription.Service.Clear();
                continue;
            }
            if (!World.Players.TryGetValue(peer, out var owner) || owner.ControlGeneration != subscription.Generation ||
                !ReferenceEquals(owner.ControlledShip, subscription.Observer) ||
                ResolveNetworkEntity(subscription.ObserverIndex) != subscription.Observer?.EntityId ||
                ResolveNetworkEntity(subscription.TargetIndex) != subscription.Target.EntityId ||
                !ValidScanPair(subscription.Observer!, subscription.Target)) subscription.Target = null;
            PublishScan(peer, subscription);
        }
    }

    private void PublishScan(int peer, ScanSubscription subscription)
    {
        var summary = subscription.Target == null ? null : subscription.Service.GetSummary(subscription.Target);
        if (summary != null && summary.Revision == subscription.SentRevision) return;
        using var payload = summary == null ? new Godot.Collections.Array() : ScannerSummaryCodec.Encode(summary);
        if (RpcId(peer, nameof(ReceiveScanSummary), Synchronization!.SessionWireIdentity,
                subscription.ObserverIndex, subscription.Generation, subscription.Identity, subscription.TargetIndex, payload) != Error.Ok)
        { FailSession("Scanner summary send failed."); return; }
        subscription.SentRevision = summary?.Revision ?? 0;
        if (summary == null) subscription.Service.Clear();
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveScanSummary(string session, int observerIndex, long generation, long identity, int targetIndex,
        Godot.Collections.Array payload)
    {
        if (!IsHostMessage() || Synchronization == null || session != Synchronization.SessionWireIdentity ||
            _clientJoin.Phase != ClientJoinPhase.Ready || identity != _scanIdentity || generation != _scanGeneration ||
            _scanObserver == null || _scanTarget == null || World.LocalPlayer?.Participant is not { } owner ||
            owner.ControlGeneration != generation || !ReferenceEquals(owner.ControlledShip, _scanObserver) ||
            ResolveNetworkEntity(observerIndex) != _scanObserver.EntityId || ResolveNetworkEntity(targetIndex) != _scanTarget.EntityId ||
            !ValidScanPair(_scanObserver, _scanTarget)) return;
        if (payload.Count == 0)
        {
            ScanSummary = null;
            checked { _scanIdentity++; }
            _scanRequestPending = true;
            return;
        }
        if (!ScannerSummaryCodec.TryDecode(payload, GameplayDefinitions.Current, out var summary))
        { FailSession("Invalid scanner summary."); return; }
        if (ScanSummary != null && summary!.Revision <= ScanSummary.Revision) return;
        ScanSummary = summary;
        _scanRequestPending = false;
    }

    private void ClearScanner()
    {
        _scanSubscriptions.Clear();
        _scanRequestTimes.Clear();
        _localScanService.Clear();
        _scanTarget = _scanObserver = null;
        ScanSummary = null;
        _scanRequestPending = false;
    }
}
