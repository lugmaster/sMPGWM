using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private static int ToolProfileCount => GameplayDefinitions.Current.ToolPresentations.All.Count;
    private readonly AcceptedToolPulse[] _toolPulses = new AcceptedToolPulse[WorldTopology.MaxEntities * 9];
    private readonly AcceptedToolPulse[] _decodedToolPulses = new AcceptedToolPulse[ToolPulseCodec.MaxEvents];
    private readonly byte[][] _toolPulsePackets = CreateToolPulsePackets();
    private int _toolPulseCount;
    private readonly ShotSequenceWindow _toolPulseSequences = new();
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
        var value = new AcceptedToolPulse(SynchronizationCoordinator.Session, pulse.Tick, GetNetworkEntityIndex(pulse.Shooter),
            pulse.Item, pulse.Sequence, pulse.Kind, pulse.Profile, pulse.DurationTicks, pulse.Origin, pulse.Endpoint);
        if (!ToolPulseCodec.IsValid(value, ToolProfileCount)) return;
        ToolPulseReceived?.Invoke(value);
        if (_toolPulseCount == _toolPulses.Length) PublishToolPulses();
        _toolPulses[_toolPulseCount++] = value;
    }

    public void PublishToolPulses()
    {
        if (!IsHost() || SynchronizationCoordinator == null || _toolPulseCount == 0) return;
        var recipients = _joins.Snapshot();
        for (var offset = 0; offset < _toolPulseCount; offset += ToolPulseCodec.MaxEvents)
        {
            var count = Math.Min(ToolPulseCodec.MaxEvents, _toolPulseCount - offset);
            var bytes = _toolPulsePackets[count - 1];
            ToolPulseCodec.EncodeInto(SynchronizationCoordinator.Session, _toolPulses.AsSpan(offset, count), bytes, ToolProfileCount);
            using Variant payload = bytes;
            foreach (var (peer, join) in recipients)
                if (join.Phase == PeerJoinPhase.Ready && CanSendToPeer(peer))
                    RpcId(peer, MethodName.ReceiveToolPulses, (ReadOnlySpan<Variant>)[payload]);
        }
        _toolPulseCount = 0;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Unreliable,
        TransferChannel = NetworkChannels.Realtime)]
    private void ReceiveToolPulses(byte[] bytes)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.Ready || SynchronizationCoordinator == null ||
            !ToolPulseCodec.TryDecode(bytes, _decodedToolPulses, ToolProfileCount, out var session, out var count) ||
            session != SynchronizationCoordinator.Session) return;
        var now = (long)SynchronizationCoordinator.PresentationTick;
        for (var i = 0; i < count; i++)
        {
            var pulse = _decodedToolPulses[i];
            if (now >= pulse.Tick + pulse.DurationTicks ||
                !_toolPulseSequences.Accept(session, pulse.Item, pulse.Sequence, pulse.Tick, now)) continue;
            ToolPulseReceived?.Invoke(pulse);
        }
    }

#if DEBUG
    public void LogMiningHit(MiningHit hit)
    {
        if (Log.IsEnabled(LogLevel.Trace)) Log.Trace($"Mining laser hit asteroid {hit.Field}/{hit.Generation}/{hit.Slot}: ship {hit.Shooter}, tool {hit.Item}, pulse {hit.Sequence}, tick {hit.Tick}.");
    }
#endif

    private void ClearToolPulses(Guid session, long cutoff)
    {
        _toolPulseCount = 0;
        _toolPulseSequences.Clear(session, cutoff);
    }
}
