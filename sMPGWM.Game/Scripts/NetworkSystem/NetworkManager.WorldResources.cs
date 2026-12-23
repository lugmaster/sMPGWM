using System;
using Godot;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly WorldResourceReplication _worldResources = new();
    private readonly OreReleaseBatch _oreReleases = new();
    private bool _hasResourceBaseline => _worldResources.HasBaseline;
    internal event Action<int>? ItemsPickedUp;
    internal event Action<Vector2>? OreReleased;

    // A drop can be collected in the same step, before either change reaches a resource snapshot.
    private void OnLootCollected(int peer, int stacks)
    {
        if (peer == 1) ItemsPickedUp?.Invoke(stacks);
        else if (IsHost() && SynchronizationCoordinator != null && _joins.Is(peer, PeerJoinPhase.Ready) && CanSendToPeer(peer))
        {
            PublishOreReleases();
            RpcId(peer, MethodName.ReceiveItemPickup, SynchronizationCoordinator.SessionWireIdentity, stacks);
        }
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveItemPickup(string session, int stacks)
    {
        if (IsHostMessage() && _clientJoin.Phase == ClientJoinPhase.Ready &&
            SynchronizationCoordinator?.SessionWireIdentity == session && stacks is > 0 and <= WorldLootStore.MaxDrops)
            ItemsPickedUp?.Invoke(stacks);
    }

    private void OnAsteroidDroppedLoot(Vector2 position)
    {
        OreReleased?.Invoke(position);
        if (!IsHost() || SynchronizationCoordinator == null || _joins.Snapshot().Length == 0) return;
        _oreReleases.Add(position);
        if (_oreReleases.Full) PublishOreReleases();
    }

    private void PublishOreReleases()
    {
        if (!_oreReleases.Pending || SynchronizationCoordinator == null) return;
        using Variant payload = _oreReleases.Take(SynchronizationCoordinator.Session);
        foreach (var (peer, join) in _joins.Snapshot())
            if (join.Phase == PeerJoinPhase.Ready && CanSendToPeer(peer))
                RpcId(peer, MethodName.ReceiveOreRelease, (ReadOnlySpan<Variant>)[payload]);
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveOreRelease(byte[] packet)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.Ready || SynchronizationCoordinator == null) return;
        Span<Vector2> positions = stackalloc Vector2[OreReleaseBatch.Capacity];
        if (!OreReleaseBatch.TryDecode(packet, SynchronizationCoordinator.Session, positions, out var count)) return;
        for (var i = 0; i < count; i++) OreReleased?.Invoke(positions[i]);
    }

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
        PublishOreReleases();
        PublishAsteroidFields();
        if (!IsHost() || SynchronizationCoordinator == null || !_worldResources.PrepareChanges(GameWorld)) return;
        var recipients = _joins.Snapshot();
        var first = 0;
        while (first < recipients.Length && !recipients[first].Value.ReceivesWorld) first++;
        if (first == recipients.Length) return;
        for (var index = 0; index < _worldResources.ChunkCount; index++)
        {
            using var packet = _worldResources.EncodeChunk(SynchronizationCoordinator.SessionWireIdentity, index);
            using Variant payload = packet;
            foreach (var (peer, join) in recipients.AsSpan(first))
            {
                if (!join.ReceivesWorld || !CanSendToPeer(peer)) continue;
                if (RpcId(peer, MethodName.ReceiveWorldResources, (ReadOnlySpan<Variant>)[payload]) != Error.Ok)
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

    private void ClearWorldResources()
    {
        if (GameWorld != null)
        {
            GameWorld.LootCollected -= OnLootCollected;
            GameWorld.AsteroidDroppedLoot -= OnAsteroidDroppedLoot;
        }
        ItemsPickedUp = null;
        OreReleased = null;
        _oreReleases.Clear();
        _worldResources.Reset();
    }
}
