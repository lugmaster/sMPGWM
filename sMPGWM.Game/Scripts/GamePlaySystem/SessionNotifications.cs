using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using sMPGWM.Scripts.MessageSystem;

namespace sMPGWM.Scripts.GamePlaySystem;

internal sealed class SessionNotifications(MessageController messages)
{
    private static readonly ContextLogger Log = new(nameof(SessionNotifications));

    public void MembershipChanged(int peer, bool joined, string reason)
    {
        var text = $"Player {peer} {(joined ? "joined" : "left")}" +
                   (string.IsNullOrEmpty(reason) ? "." : $": {reason}");
        Log.Debug(text);
        Receive(Guid.NewGuid().ToString("N"), text);
    }

    public void LocalJoined(string gameName)
    {
        var text = string.IsNullOrWhiteSpace(gameName) ? "You joined the game." : $"You joined game {gameName}.";
        Log.Debug(text);
        Receive("network-local-join", text);
    }

    private void Receive(string id, string text)
    {
        messages.RegisterSender(new MessageSender("network", "Session"));
        messages.Receive(id, "network", text, text, MessageType.NonBlocking);
    }
}
