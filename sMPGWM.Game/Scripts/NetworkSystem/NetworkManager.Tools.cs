using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using Godot;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly MiningHitEvent[] _miningHits = new MiningHitEvent[WorldTopology.MaxEntities * 9];
    private readonly MiningHitEvent[] _decodedMiningHits = new MiningHitEvent[MiningHitCodec.MaxEvents];
    private readonly byte[][] _miningPackets = CreateMiningPackets();
    private int _miningHitCount;
    private long _miningBatch, _receivedMiningBatch;
    private readonly AcceptedToolPulse[] _toolPulses = new AcceptedToolPulse[WorldTopology.MaxEntities * 9];
    private readonly AcceptedToolPulse[] _decodedToolPulses = new AcceptedToolPulse[ToolPulseCodec.MaxEvents];
    private readonly byte[][] _toolPulsePackets = CreateToolPulsePackets();
    private int _toolPulseCount;
    private long _toolPulseBatch, _receivedToolPulseBatch;
    public event Action<AcceptedToolPulse>? ToolPulseReceived;

    private static byte[][] CreateToolPulsePackets()
    {
        var packets = new byte[ToolPulseCodec.MaxEvents][];
        for (var i = 0; i < packets.Length; i++) packets[i] = new byte[ToolPulseCodec.HeaderBytes + (i + 1) * ToolPulseCodec.EventBytes];
        return packets;
    }

    public void StageToolPulse(ToolPulse pulse)
    {
        if (!IsHost() || SynchronizationCoordinator == null || SynchronizationCoordinator.Session == Guid.Empty) return;
        var value = new AcceptedToolPulse(SynchronizationCoordinator.Session, pulse.Tick, GetWeaponEntityIndex(pulse.Shooter),
            pulse.Item, pulse.Sequence, pulse.Kind, pulse.DurationTicks, pulse.Origin, pulse.Endpoint);
        if (!ToolPulseCodec.IsValid(value)) return;
        ToolPulseReceived?.Invoke(value);
        if (_toolPulseCount == _toolPulses.Length) PublishToolPulses();
        _toolPulses[_toolPulseCount++] = value;
    }

    private void PublishToolPulses()
    {
        if (!IsHost() || SynchronizationCoordinator == null || _toolPulseCount == 0) return;
        var recipients = _joins.Snapshot();
        for (var offset = 0; offset < _toolPulseCount; offset += ToolPulseCodec.MaxEvents)
        {
            var count = Math.Min(ToolPulseCodec.MaxEvents, _toolPulseCount - offset);
            var bytes = _toolPulsePackets[count - 1];
            ToolPulseCodec.EncodeInto(SynchronizationCoordinator.Session, checked(++_toolPulseBatch), _toolPulses.AsSpan(offset, count), bytes);
            using Variant payload = bytes;
            foreach (var (peer, join) in recipients)
                if (join.Phase == PeerJoinPhase.Ready && CanSendToPeer(peer))
                    RpcId(peer, MethodName.ReceiveToolPulses, (ReadOnlySpan<Variant>)[payload]);
        }
        _toolPulseCount = 0;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveToolPulses(byte[] bytes)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.Ready || SynchronizationCoordinator == null ||
            !ToolPulseCodec.TryDecode(bytes, _decodedToolPulses, out var session, out var batch, out var count) ||
            session != SynchronizationCoordinator.Session || batch <= _receivedToolPulseBatch) return;
        _receivedToolPulseBatch = batch;
        for (var i = 0; i < count; i++)
            if (_decodedToolPulses[i].Tick > WeaponBaselineCutoff) ToolPulseReceived?.Invoke(_decodedToolPulses[i]);
    }

    private static byte[][] CreateMiningPackets()
    {
        var packets = new byte[MiningHitCodec.MaxEvents][];
        for (var i = 0; i < packets.Length; i++) packets[i] = new byte[MiningHitCodec.HeaderBytes + (i + 1) * MiningHitCodec.EventBytes];
        return packets;
    }

    public void StageMiningHit(MiningHit hit)
    {
        if (!IsHost() || SynchronizationCoordinator == null || SynchronizationCoordinator.Session == Guid.Empty) return;
        var value = new MiningHitEvent(hit.Tick, GetWeaponEntityIndex(hit.Shooter), hit.Item, hit.Sequence, hit.Field, hit.Generation, hit.Slot);
        if (!MiningHitCodec.IsValid(value) || !GameWorld.TryResolveAsteroidIdentity(hit.Field, hit.Generation, hit.Slot, out _)) return;
        LogMiningHit(value);
        if (_miningHitCount == _miningHits.Length) PublishMiningHits();
        _miningHits[_miningHitCount++] = value;
    }

    public void PublishMiningHits()
    {
        PublishToolPulses();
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
            if (_decodedMiningHits[i].Tick > WeaponBaselineCutoff && GameWorld.TryResolveAsteroidIdentity(
                _decodedMiningHits[i].Field, _decodedMiningHits[i].Generation, _decodedMiningHits[i].Slot, out _))
                LogMiningHit(_decodedMiningHits[i]);
    }

    [System.Diagnostics.Conditional("DEBUG")]
    private static void LogMiningHit(MiningHitEvent hit)
    {
        if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"Mining laser hit asteroid {hit.Field}/{hit.Generation}/{hit.Slot}: ship {hit.Shooter}, tool {hit.Item}, pulse {hit.Sequence}, tick {hit.Tick}.");
    }

    private void ClearMiningHits(bool newSession)
    {
        _toolPulseCount = 0;
        if (newSession) { _toolPulseBatch = 0; _receivedToolPulseBatch = 0; }
        _miningHitCount = 0;
        if (newSession) { _miningBatch = 0; _receivedMiningBatch = 0; }
    }
}
