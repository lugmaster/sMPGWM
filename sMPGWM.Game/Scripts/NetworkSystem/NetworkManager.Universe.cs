using System;
using Godot;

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
            ReportInitialization("Universe: reconstructing host celestial layout and resources");
            if (!UniverseManifestCodec.TryReadSelection(payload, out var manifest))
                { FailSession("Invalid or incompatible universe manifest."); return; }
            GameWorld.InstallUniverse(manifest);
            _universeReceived = true;
        }
        catch (ArgumentException error) { FailSession("Rejected host state: " + error.Message); }
        catch (Exception error) { Log.Error("Universe synchronization failed.", error); FailSession($"Universe synchronization failed: {error.Message}"); }
    }
}
