using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private static int ToolProfileCount => GameplayDefinitions.Current.ToolPresentations.All.Count;
    private readonly AcceptedToolPulse[] _toolPulses = new AcceptedToolPulse[WorldTopology.MaxEntities * 2];
    private readonly AcceptedToolPulse[] _decodedToolPulses = new AcceptedToolPulse[ToolPulseCodec.MaxEvents];
    private readonly byte[][] _toolPulsePackets = SynchronizationCoordinator.CreateBuffers(
        ToolPulseCodec.MaxEvents + 1, ToolPulseCodec.HeaderBytes, ToolPulseCodec.EventBytes);
    private int _toolPulseCount;
    private readonly ShotSequenceWindow _toolPulseSequences = new();
    public event Action<AcceptedToolPulse>? ToolPulseReceived;

    internal void ToggleTool(string slotKey, long asteroid = 0, long asteroidGeneration = 0)
    {
        if (_stopped || SynchronizationCoordinator == null || !ItemBaselineReady ||
            GameWorld.LocalParticipant is not { ControlledShip: { } ship } owner) return;
        var equipment = ship.EquipmentController;
        var slot = equipment.FindSlot(slotKey);
        if (slot < 0 || equipment.EquipmentSnapshot.Slots[slot] is not { ItemDefinition: ItemSystem.ToolItemDefinition } item)
            return;
        var entity = GetNetworkEntityIndex(ship.EntityId);
        if (entity <= 0 || !FlushAbilitySelection()) return;
        var id = checked((long)item.Id.Value);
        if (IsHost())
            GameplaySimulation.ToolSimulation.QueueToggle(owner.ControllingPeerId, owner.ControlGeneration,
                equipment.Revision, slot, id, asteroid, asteroidGeneration);
        else if (_clientJoin.Phase == ClientJoinPhase.Ready)
            RpcId(1, nameof(RequestToolToggle), SynchronizationCoordinator.SessionWireIdentity, entity,
                owner.ControlGeneration, equipment.Revision, slot, id, asteroid, asteroidGeneration);
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestToolToggle(string session, int entity, long generation, long revision, int slot, long item,
        long asteroid, long asteroidGeneration)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || !MovementReady(peer) || SynchronizationCoordinator == null ||
            session != SynchronizationCoordinator.SessionWireIdentity || entity <= 0 ||
            !GameWorld.Players.TryGetValue(peer, out var player) || player.ControlGeneration != generation ||
            player.ControlledShip is not { } ship || ResolveNetworkEntity(entity) != ship.EntityId) return;
        GameplaySimulation.ToolSimulation.QueueToggle(peer, generation, revision, slot, item, asteroid, asteroidGeneration);
    }

    public void StageToolPulse(ToolPulse pulse)
    {
        if (!IsHost() || SynchronizationCoordinator == null || SynchronizationCoordinator.Session == Guid.Empty) return;
        var value = new AcceptedToolPulse(SynchronizationCoordinator.Session, pulse.Tick, GetNetworkEntityIndex(pulse.Shooter),
            pulse.Item, pulse.Sequence, pulse.Kind, pulse.Profile, pulse.DurationTicks, pulse.Origin, pulse.Endpoint, pulse.StrokeEnd);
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
            var bytes = _toolPulsePackets[count];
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
