using System;
using Godot;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Scripts.NetworkSystem;

public partial class NetworkManager
{
    private bool _universeReceived;

    private bool SendUniverse(int peer)
    {
        var manifest = GameWorld.Universe ?? throw new InvalidOperationException("Host universe is not prepared.");
        using var payload = UniverseManifestCodec.Encode(manifest);
        return RpcId(peer, nameof(ReceiveUniverse), payload) == Error.Ok;
    }

    [Rpc(MultiplayerApi.RpcMode.Authority, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceiveUniverse(Godot.Collections.Array payload)
    {
        if (!IsHostMessage() || _clientJoin.Phase != ClientJoinPhase.AwaitingSnapshot || _universeReceived) return;
        try
        {
            var local = UniverseGenerator.GenerateDefault();
            if (!UniverseManifestCodec.TryRead(payload, local, out var manifest))
                throw new InvalidOperationException("Invalid or incompatible universe manifest.");
            GameWorld.InstallUniverse(manifest);
            _universeReceived = true;
        }
        catch (Exception error) { FailSession($"Universe synchronization failed: {error.Message}"); }
    }
}
