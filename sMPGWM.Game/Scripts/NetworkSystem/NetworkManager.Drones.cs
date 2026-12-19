using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly AcceptedDroneLaunch[] _stagedDrones = new AcceptedDroneLaunch[
        AbilityCommandProcessor.Capacity * SimulationTiming.StepsPerNetworkTick];
    private readonly AcceptedDroneLaunch[] _decodedDrones = new AcceptedDroneLaunch[DroneLaunchCodec.MaxEvents];
    private readonly byte[][] _dronePackets = SynchronizationCoordinator.CreateBuffers(
        DroneLaunchCodec.MaxEvents + 1, DroneLaunchCodec.HeaderBytes, DroneLaunchCodec.EventBytes);
    private readonly ShotSequenceWindow _droneSequences = new();
    private int _stagedDroneCount;
    public event Action<AcceptedDroneLaunch>? DroneLaunchReceived;

    internal void StageDroneLaunch(DroneLaunch launch)
    {
        if (!IsHost() || SynchronizationCoordinator == null) return;
        var value = new AcceptedDroneLaunch(SynchronizationCoordinator.Session, launch.Tick, launch.Sequence,
            GetNetworkEntityIndex(launch.Caster), GetNetworkEntityIndex(launch.Target), launch.ItemIndex, launch.Origin);
        if (!DroneLaunchCodec.IsValid(value, AbilityRuntime.GameplayCatalogues)) return;
        DroneLaunchReceived?.Invoke(value);
        if (_stagedDroneCount == _stagedDrones.Length) PublishDroneLaunches();
        _stagedDrones[_stagedDroneCount++] = value;
    }

    private void PublishDroneLaunches()
    {
        if (_stagedDroneCount == 0) return;
        var recipients = _joins.Snapshot();
        for (var offset = 0; offset < _stagedDroneCount; offset += DroneLaunchCodec.MaxEvents)
        {
            var count = Math.Min(DroneLaunchCodec.MaxEvents, _stagedDroneCount - offset);
            var bytes = _dronePackets[count];
            DroneLaunchCodec.EncodeInto(SynchronizationCoordinator!.Session, _stagedDrones.AsSpan(offset, count),
                bytes, AbilityRuntime.GameplayCatalogues);
            using Variant payload = bytes;
            foreach (var (peer, join) in recipients)
                if (join.Phase == PeerJoinPhase.Ready && CanSendToPeer(peer))
                    RpcId(peer, MethodName.ReceiveDroneLaunches, (ReadOnlySpan<Variant>)[payload]);
        }
        _stagedDroneCount = 0;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveDroneLaunches(byte[] bytes)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.Ready || SynchronizationCoordinator == null ||
            !DroneLaunchCodec.TryDecode(bytes, SynchronizationCoordinator.Session, _decodedDrones,
                AbilityRuntime.GameplayCatalogues, out var count)) return;
        var now = (long)SynchronizationCoordinator.HostEstimate;
        for (var i = 0; i < count; i++)
        {
            ref readonly var launch = ref _decodedDrones[i];
            if (_droneSequences.Accept(launch.Session, (ulong)launch.Caster, launch.Sequence, launch.Tick, now))
                DroneLaunchReceived?.Invoke(launch);
        }
    }
}
