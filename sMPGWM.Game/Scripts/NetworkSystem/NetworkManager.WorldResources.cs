using System;
using Godot;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly WorldResourceReplication _worldResources = new();
    private bool _hasResourceBaseline => _worldResources.HasBaseline;

    private bool SendWorldResourceBaseline(int peer)
    {
        _worldResources.PrepareBaseline(GameWorld);
        for (var index = 0; index < _worldResources.ChunkCount; index++)
        {
            using var packet = _worldResources.EncodeChunk(SynchronizationCoordinator!.SessionWireIdentity, index);
            if (RpcId(peer, nameof(ReceiveWorldResources), packet) == Error.Ok) continue;
            RejectJoin(peer, "World resource state send failed.");
            return false;
        }
        return SendStationDockingBaseline(peer);
    }

    private void PublishWorldResources()
    {
        PublishAsteroidFields();
        if (!IsHost() || SynchronizationCoordinator == null || !_worldResources.PrepareChanges(GameWorld)) return;
        var recipients = _joins.Snapshot();
        for (var index = 0; index < _worldResources.ChunkCount; index++)
        {
            using var packet = _worldResources.EncodeChunk(SynchronizationCoordinator.SessionWireIdentity, index);
            foreach (var (peer, join) in recipients)
            {
                if (!join.ReceivesWorld || !CanSendToPeer(peer)) continue;
                if (RpcId(peer, nameof(ReceiveWorldResources), packet) != Error.Ok)
                    RejectJoin(peer, "World resource state send failed.");
            }
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveWorldResources(Godot.Collections.Array payload)
    {
        if (!IsHostMessage() || SynchronizationCoordinator == null || !_clientJoin.HasWorld) return;
        if (payload.Count > 1 && payload[1].VariantType == Variant.Type.String &&
            payload[1].AsString() != SynchronizationCoordinator.SessionWireIdentity) return;
        if (!WorldResourceCodec.TryDecode(payload, SynchronizationCoordinator.SessionWireIdentity, out var packet))
        { FailSession("Invalid world resource packet."); return; }
        if (!_hasResourceBaseline) ReportInitialization("Network: applying initial stations and world resources");
        WorldResourceAdmission admission;
        try { admission = _worldResources.Apply(packet, GameWorld); }
        catch (ArgumentException error) { FailSession("Rejected host state: " + error.Message); return; }
        catch (Exception error) { Log.Error("World resource state failed.", error); FailSession("World resource state failed: " + error.Message); return; }
        if (admission == WorldResourceAdmission.Rejected)
        { FailSession("Invalid world resource state or chunk order."); return; }
        if (admission != WorldResourceAdmission.Complete) return;
        TryConfirmSpawnReady();
    }

    private void ClearWorldResources() => _worldResources.Reset();
}
