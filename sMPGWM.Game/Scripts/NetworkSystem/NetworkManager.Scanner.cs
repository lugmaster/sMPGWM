using System;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.SensorSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager : IScannerSummarySource
{
    private readonly HostScanSubscriptions _hostScans = new();
    private readonly ClientScanSubscription _clientScan = new();
    private int _scannerStep;
    public Func<ShipController?>? LocalScanTarget { get; set; }
    public ScannerSummary? ScannerSummary => _clientScan.ScannerSummary;

    private void MaintainScanner()
    {
        if ((++_scannerStep & 1) == 0) UpdateScanTarget(LocalScanTarget?.Invoke());
    }

    public void UpdateScanTarget(ShipController? target)
    {
        if (_stopped) return;
        var owner = GameWorld.LocalParticipant;
        var observer = owner?.ControlledShip;
        if (observer == null || target != null && !ValidScanPair(observer, target)) target = null;
        _clientScan.Update(observer, target, owner?.ControlGeneration ?? 0);
        if (IsHost())
        {
            _clientScan.RefreshLocal();
            return;
        }
        FlushScanRequest();
    }

    private bool ValidScanPair(ShipController observer, ShipController target) =>
        GameWorld.Entities.TryGetValue(observer.EntityId, out var currentObserver) && ReferenceEquals(currentObserver, observer) &&
        GameWorld.Entities.TryGetValue(target.EntityId, out var currentTarget) && ReferenceEquals(currentTarget, target) &&
        ShipSensorController.CanScan(observer, target);

    private void FlushScanRequest()
    {
        if (!_clientScan.Pending || _clientScan.Observer == null || SynchronizationCoordinator == null ||
            _clientJoin.Phase != ClientJoinPhase.Ready || !ItemBaselineReady) return;
        var now = Time.GetTicksMsec();
        if (!_clientScan.ShouldSend(now)) return;
        var observer = GetNetworkEntityIndex(_clientScan.Observer.EntityId);
        var target = _clientScan.Target == null ? 0 : GetNetworkEntityIndex(_clientScan.Target.EntityId);
        if (observer <= 0 || _clientScan.Target != null && target <= 0) return;
        _clientScan.Sent(now);
        if (RpcId(1, nameof(SubscribeScan), SynchronizationCoordinator.SessionWireIdentity, observer, _clientScan.Generation,
                _clientScan.Identity, target) != Error.Ok) FailSession("Scanner subscription send failed.");
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void SubscribeScan(string session, int observerIndex, long generation, long identity, int targetIndex)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity || !MovementReady(peer) ||
            identity <= 0 || targetIndex < 0 || !GameWorld.Players.TryGetValue(peer, out var owner) ||
            owner.ControlGeneration != generation || owner.ControlledShip is not { } observer ||
            observerIndex <= 0 || ResolveNetworkEntity(observerIndex) != observer.EntityId) return;
        ShipController? scanTarget = null;
        if (targetIndex != 0 && ResolveNetworkEntity(targetIndex) is { } entity &&
            GameWorld.Entities.TryGetValue(entity, out var target) && ValidScanPair(observer, target)) scanTarget = target;
        if (!_hostScans.TrySubscribe(peer, identity, generation, observerIndex, targetIndex, observer, scanTarget,
                Time.GetTicksMsec(), out var subscription) || targetIndex == 0) return;
        PublishScan(peer, subscription);
    }

    private void PublishScannerSummaries()
    {
        foreach (var (peer, subscription) in _hostScans)
        {
            if (subscription.Target == null) continue;
            if (!MovementReady(peer) || !CanSendToPeer(peer))
            {
                subscription.Invalidate();
                continue;
            }
            if (!GameWorld.Players.TryGetValue(peer, out var owner) || owner.ControlGeneration != subscription.Generation ||
                !ReferenceEquals(owner.ControlledShip, subscription.Observer) ||
                ResolveNetworkEntity(subscription.ObserverIndex) != subscription.Observer?.EntityId ||
                ResolveNetworkEntity(subscription.TargetIndex) != subscription.Target.EntityId ||
                !ValidScanPair(subscription.Observer!, subscription.Target)) subscription.Invalidate();
            PublishScan(peer, subscription);
        }
    }

    private void PublishScan(int peer, HostScanSubscriptions.Subscription subscription)
    {
        var summary = subscription.GetSummary();
        if (summary != null && summary.Revision == subscription.SentRevision) return;
        using var payload = summary == null ? new Godot.Collections.Array() : ScannerSummaryCodec.Encode(summary);
        if (RpcId(peer, nameof(ReceiveScanSummary), SynchronizationCoordinator!.SessionWireIdentity,
                subscription.ObserverIndex, subscription.Generation, subscription.Identity, subscription.TargetIndex, payload) != Error.Ok)
        { FailSession("Scanner summary send failed."); return; }
        subscription.Sent(summary);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveScanSummary(string session, int observerIndex, long generation, long identity, int targetIndex,
        Godot.Collections.Array payload)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            _clientJoin.Phase != ClientJoinPhase.Ready || !_clientScan.Matches(generation, identity) ||
            _clientScan.Observer == null || _clientScan.Target == null || GameWorld.LocalParticipant is not { } owner ||
            owner.ControlGeneration != generation || !ReferenceEquals(owner.ControlledShip, _clientScan.Observer) ||
            ResolveNetworkEntity(observerIndex) != _clientScan.Observer.EntityId || ResolveNetworkEntity(targetIndex) != _clientScan.Target.EntityId ||
            !ValidScanPair(_clientScan.Observer, _clientScan.Target)) return;
        if (payload.Count == 0)
        {
            _clientScan.Receive(null);
            return;
        }
        if (!ScannerSummaryCodec.TryDecode(payload, GameplayDefinitions.Current, out var summary))
        { FailSession("Invalid scanner summary."); return; }
        _clientScan.Receive(summary);
    }

    private void ClearScanner()
    {
        _hostScans.Clear();
        _clientScan.Clear();
    }
}
