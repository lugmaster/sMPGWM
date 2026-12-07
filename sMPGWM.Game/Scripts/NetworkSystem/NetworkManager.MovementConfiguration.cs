using System;
using Godot;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    public void PublishMovementConfigurations(byte[] bytes)
    {
        if (!IsHost()) return;
        using Variant payload = bytes;
        foreach (var (peer, join) in _joins.Snapshot())
            if (join.ReceivesWorld && CanSendToPeer(peer) &&
                RpcId(peer, MethodName.ReceiveMovementConfigurations, (ReadOnlySpan<Variant>)[payload]) != Error.Ok)
                RejectJoin(peer, "Movement configuration send failed.");
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveMovementConfigurations(byte[] bytes)
    {
        if (IsHostMessage() && _clientJoin.HasWorld && !SynchronizationCoordinator!.ReceiveConfigurations(bytes))
            FailSession("Invalid movement configuration update.");
    }
}
