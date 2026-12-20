using System;
using System.Runtime.InteropServices;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using static sMPGWM.Scripts.WorldSystem.GameWorld;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private readonly TemporaryArea[] _decodedAreas = new TemporaryArea[MaximumAreas];
    private readonly DeployedOrb[] _decodedOrbs = new DeployedOrb[MaximumOrbs];
    private readonly byte[,][] _areaPackets = new byte[MaximumAreas + 1, MaximumOrbs + 1][];
    private Func<string, int>? _areaEntityIndex;
    private Func<int, string?>? _areaEntity;
    private long _publishedAreaRevision;
    private long _receivedAreaTick = -1;

    private byte[] AreaSnapshot()
    {
        var areas = CollectionsMarshal.AsSpan(GameWorld.Areas);
        var orbs = CollectionsMarshal.AsSpan(GameWorld.Orbs);
        var packet = _areaPackets[areas.Length, orbs.Length] ??= new byte[AreaSnapshotCodec.HeaderBytes +
            areas.Length * AreaSnapshotCodec.RowBytes + orbs.Length * AreaSnapshotCodec.OrbBytes];
        AreaSnapshotCodec.EncodeInto(SynchronizationCoordinator!.Session, SynchronizationCoordinator.CompletedTick,
            GameWorld.AreaRevision, areas, orbs, AbilityRuntime.GameplayCatalogues, _areaEntityIndex ??= GetNetworkEntityIndex, packet);
        return packet;
    }

    private void PublishAreas()
    {
        if (_publishedAreaRevision == GameWorld.AreaRevision || SynchronizationCoordinator == null) return;
        using Variant payload = AreaSnapshot();
        foreach (var (peer, join) in _joins.Snapshot())
            if (join.Phase == PeerJoinPhase.Ready && CanSendToPeer(peer) &&
                RpcId(peer, MethodName.ReceiveAreas, (ReadOnlySpan<Variant>)[payload]) != Error.Ok) return;
        _publishedAreaRevision = GameWorld.AreaRevision;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveAreas(byte[] bytes)
    {
        if (!IsHostMessage() || !_clientJoin.HasWorld || SynchronizationCoordinator == null ||
            !AreaSnapshotCodec.TryDecode(bytes, SynchronizationCoordinator.Session, _receivedAreaTick,
                _receivedAreaTick < 0 ? -1 : GameWorld.AreaRevision, AbilityRuntime.GameplayCatalogues, _areaEntity ??= ResolveNetworkEntity,
                _decodedAreas, _decodedOrbs, out var tick, out var revision, out var count, out var orbCount)) return;
        _receivedAreaTick = tick;
        GameWorld.ReplaceAreas(_decodedAreas.AsSpan(0, count), _decodedOrbs.AsSpan(0, orbCount), revision);
    }
}
