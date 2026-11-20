using Godot;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    public bool Respawn()
    {
        if (_stopped || SynchronizationCoordinator == null || GameWorld.LocalPlayer?.PlayerSession is not { } owner ||
            owner.ControlledShip is not { } ship || ship.ShipRuntime.IsAlive) return false;
        if (IsHost()) return GameWorld.RequestRespawn(owner.ControllingPeerId, ship.EntityId, owner.ControlGeneration);
        return _clientJoin.Phase == ClientJoinPhase.Ready &&
            RpcId(1, nameof(RequestRespawn), SynchronizationCoordinator.SessionWireIdentity,
                GetWeaponEntityIndex(ship.EntityId), owner.ControlGeneration) == Error.Ok;
    }

    [Rpc(MultiplayerApi.RpcMode.AnyPeer, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void RequestRespawn(string session, int entity, long generation)
    {
        var peer = Multiplayer.GetRemoteSenderId();
        if (!IsHost() || SynchronizationCoordinator == null || session != SynchronizationCoordinator.SessionWireIdentity ||
            !MovementReady(peer) || entity <= 0 || ResolveNetworkEntity(entity) is not { } name) return;
        GameWorld.RequestRespawn(peer, name, generation);
    }
}
