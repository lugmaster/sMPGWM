using System.Collections.Generic;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class LanReconnectCredentials
{
    private static readonly Dictionary<string, string> Credentials = new();
    internal static string Get(string world) => Credentials.GetValueOrDefault(world, "");
    internal static void Remember(string world, string credential)
    {
        if (!Credentials.ContainsKey(world) && Credentials.Count >= 16) Credentials.Clear();
        Credentials[world] = credential;
    }
}
