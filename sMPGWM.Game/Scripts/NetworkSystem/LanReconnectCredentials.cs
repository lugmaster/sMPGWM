using System;
using System.IO;
using System.Security.Cryptography;
using sMPGWM.Scripts.FileLoadingSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class LanReconnectCredentials
{
    internal const string UserPath = "user://lan_client.id";
    private const int IdBytes = 32;

    internal static byte[] ForWorld(string path, Guid world)
    {
        if (world == Guid.Empty) throw new ArgumentException("Missing economy world ID.", nameof(world));
        var saved = AtomicTextFile.ReadOrCreate(path, IdBytes * 2,
            static () => Convert.ToHexString(RandomNumberGenerator.GetBytes(IdBytes)));
        if (saved.Length != IdBytes * 2) throw new InvalidDataException("Invalid LAN client ID length.");
        var id = Convert.FromHexString(saved);
        // The private client ID stays on disk. Each world receives a different reconnect credential.
        return HMACSHA256.HashData(id, world.ToByteArray());
    }

    internal static string AccountKey(ReadOnlySpan<byte> credential)
    {
        if (credential.Length != SHA256.HashSizeInBytes)
            throw new InvalidOperationException("Invalid LAN credential.");
        return "lan:" + Convert.ToHexString(SHA256.HashData(credential));
    }
}
