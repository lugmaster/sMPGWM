using Godot;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    public bool Respawn()
    {
        if (_stopped || Synchronization == null || World.LocalPlayer?.Participant is not { } owner ||
            owner.ControlledShip is not { } ship || ship.Runtime.IsAlive) return false;
        if (IsHost()) return World.RequestRespawn(owner.ControllingPeerId, ship.EntityId, owner.ControlGeneration);
        return _clientJoin.Phase == ClientJoinPhase.Ready &&
            RpcId(1, nameof(RequestRespawn), Synchronization.SessionWireIdentity,
                GetWeaponEntityIndex(ship.EntityId), owner.ControlGeneration) == Error.Ok;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestRespawn(string session, int entity, long generation)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || Synchronization == null || session != Synchronization.SessionWireIdentity ||
            !MovementReady(peer) || entity <= 0 || ResolveNetworkEntity(entity) is not { } name) return;
        World.RequestRespawn(peer, name, generation);
    }
}
