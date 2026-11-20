using System;
using System.Net;
using Godot;

namespace sMPGWM.Scripts.NetworkSystem.NetworkInternal;

public partial class EnetNetwork : BaseNetwork
{
    protected override void StartTransport()
    {
        var hosting = NetworkStartupData.Role == NetworkRole.Host;
        if (NetworkStartupData.Port is < 1 or > 65535 || (!hosting && !IPAddress.TryParse(NetworkStartupData.Address, out _)))
        {
            FailTransport("Invalid LAN endpoint.");
            return;
        }
        Subscribe(() => Multiplayer.ConnectedToServer += ReadyTransport, () => Multiplayer.ConnectedToServer -= ReadyTransport);
        Subscribe(() => Multiplayer.ConnectionFailed += Disconnected, () => Multiplayer.ConnectionFailed -= Disconnected);
        Subscribe(() => Multiplayer.ServerDisconnected += Disconnected, () => Multiplayer.ServerDisconnected -= Disconnected);
        var peer = new ENetMultiplayerPeer();
        Peer = peer;
        var result = hosting
            ? peer.CreateServer(NetworkStartupData.Port, Math.Max(1, NetworkStartupData.MaxPlayers - 1))
            : peer.CreateClient(NetworkStartupData.Address, NetworkStartupData.Port);
        if (result != Error.Ok) { FailTransport($"ENet startup failed: {result}"); return; }
        Multiplayer.MultiplayerPeer = peer;
        if (hosting) ReadyTransport();
    }

    private void Disconnected() => FailTransport("Server disconnected or connection failed.");
}
