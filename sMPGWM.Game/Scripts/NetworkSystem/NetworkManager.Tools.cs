using System;
using Godot;
using sMPGWM.Scripts.ToolSystem;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly MiningHitEvent[] _miningHits = new MiningHitEvent[WorldTopology.MaxEntities * 9];
    private readonly MiningHitEvent[] _decodedMiningHits = new MiningHitEvent[MiningHitCodec.MaxEvents];
    private readonly byte[][] _miningPackets = CreateMiningPackets();
    private int _miningHitCount;
    private long _miningBatch, _receivedMiningBatch;

    private static byte[][] CreateMiningPackets()
    {
        var packets = new byte[MiningHitCodec.MaxEvents][];
        for (var i = 0; i < packets.Length; i++) packets[i] = new byte[MiningHitCodec.HeaderBytes + (i + 1) * MiningHitCodec.EventBytes];
        return packets;
    }

    public void StageMiningHit(MiningHit hit)
    {
        if (!IsHost() || SynchronizationCoordinator == null || SynchronizationCoordinator.Session == Guid.Empty) return;
        var value = new MiningHitEvent(hit.Tick, GetWeaponEntityIndex(hit.Shooter), hit.Item, hit.Sequence, hit.Asteroid);
        if (!MiningHitCodec.IsValid(value)) return;
        LogMiningHit(value);
        if (_miningHitCount == _miningHits.Length) PublishMiningHits();
        _miningHits[_miningHitCount++] = value;
    }

    public void PublishMiningHits()
    {
        if (!IsHost() || SynchronizationCoordinator == null || _miningHitCount == 0) return;
        var recipients = _joins.Snapshot();
        for (var offset = 0; offset < _miningHitCount; offset += MiningHitCodec.MaxEvents)
        {
            var count = Math.Min(MiningHitCodec.MaxEvents, _miningHitCount - offset);
            var bytes = _miningPackets[count - 1];
            MiningHitCodec.EncodeInto(SynchronizationCoordinator.Session, checked(++_miningBatch), _miningHits.AsSpan(offset, count), bytes);
            using Variant payload = bytes;
            foreach (var (peer, join) in recipients)
                if (join.Phase == PeerJoinPhase.Ready && CanSendToPeer(peer))
                    RpcId(peer, MethodName.ReceiveMiningHits, (ReadOnlySpan<Variant>)[payload]);
        }
        _miningHitCount = 0;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveMiningHits(byte[] bytes)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.Ready || SynchronizationCoordinator == null ||
            !MiningHitCodec.TryDecode(bytes, _decodedMiningHits, out var session, out var batch, out var count) ||
            session != SynchronizationCoordinator.Session || batch <= _receivedMiningBatch) return;
        _receivedMiningBatch = batch;
        for (var i = 0; i < count; i++)
            if (_decodedMiningHits[i].Tick > WeaponBaselineCutoff) LogMiningHit(_decodedMiningHits[i]);
    }

    private static void LogMiningHit(MiningHitEvent hit) =>
        Logger.Info($"Mining laser hit asteroid {hit.Asteroid}: ship {hit.Shooter}, tool {hit.Item}, pulse {hit.Sequence}, tick {hit.Tick}.");

    private void ClearMiningHits(bool newSession)
    {
        _miningHitCount = 0;
        if (newSession) { _miningBatch = 0; _receivedMiningBatch = 0; }
    }
}
