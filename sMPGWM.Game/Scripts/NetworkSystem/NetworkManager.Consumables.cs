using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly AcceptedConsumableUse[] _stagedConsumables = new AcceptedConsumableUse[
        AbilityCommandProcessor.Capacity * SimulationTiming.StepsPerNetworkTick];
    private readonly AcceptedConsumableUse[] _decodedConsumables = new AcceptedConsumableUse[ConsumableUseCodec.MaxEvents];
    private readonly byte[][] _consumablePackets = SynchronizationCoordinator.CreateBuffers(
        ConsumableUseCodec.MaxEvents + 1, ConsumableUseCodec.HeaderBytes, ConsumableUseCodec.EventBytes);
    private readonly ShotSequenceWindow _consumableSequences = new();
    private int _stagedConsumableCount;
    public event Action<AcceptedConsumableUse>? ConsumableUseReceived;

    internal void StageConsumableUse(ConsumableUse use)
    {
        if (!IsHost() || SynchronizationCoordinator == null) return;
        var value = new AcceptedConsumableUse(SynchronizationCoordinator.Session, use.Tick, use.Sequence,
            GetNetworkEntityIndex(use.Caster), GetNetworkEntityIndex(use.Target), use.ItemIndex, use.Origin);
        if (!ConsumableUseCodec.IsValid(value, AbilityRuntime.GameplayCatalogues)) return;
        ConsumableUseReceived?.Invoke(value);
        if (_stagedConsumableCount == _stagedConsumables.Length) PublishConsumableUses();
        _stagedConsumables[_stagedConsumableCount++] = value;
    }

    private void PublishConsumableUses()
    {
        if (_stagedConsumableCount == 0) return;
        var recipients = _joins.Snapshot();
        for (var offset = 0; offset < _stagedConsumableCount; offset += ConsumableUseCodec.MaxEvents)
        {
            var count = Math.Min(ConsumableUseCodec.MaxEvents, _stagedConsumableCount - offset);
            var bytes = _consumablePackets[count];
            ConsumableUseCodec.EncodeInto(SynchronizationCoordinator!.Session, _stagedConsumables.AsSpan(offset, count),
                bytes, AbilityRuntime.GameplayCatalogues);
            using Variant payload = bytes;
            foreach (var (peer, join) in recipients)
                if (join.Phase == PeerJoinPhase.Ready && CanSendToPeer(peer))
                    RpcId(peer, MethodName.ReceiveConsumableUses, (ReadOnlySpan<Variant>)[payload]);
        }
        _stagedConsumableCount = 0;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveConsumableUses(byte[] bytes)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.Ready || SynchronizationCoordinator == null ||
            !ConsumableUseCodec.TryDecode(bytes, SynchronizationCoordinator.Session, _decodedConsumables,
                AbilityRuntime.GameplayCatalogues, out var count)) return;
        var now = (long)SynchronizationCoordinator.HostEstimate;
        for (var i = 0; i < count; i++)
        {
            ref readonly var use = ref _decodedConsumables[i];
            if (_consumableSequences.Accept(use.Session, (ulong)use.Caster, use.Sequence, use.Tick, now))
                ConsumableUseReceived?.Invoke(use);
        }
    }
}
