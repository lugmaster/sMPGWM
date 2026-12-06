using System;
using System.IO;
using System.Globalization;
using System.Text;
using System.Security.Cryptography;
using Godot;
using FileAccess = System.IO.FileAccess;

namespace sMPGWM.Scripts.AsteroidSystem;

internal sealed class AsteroidColliderCache(string root)
{
    private const int Magic = 0x41535431;
    private const int MaximumBytes = 4096;

    internal Vector2[][]? Read(string key)
    {
        try
        {
            var path = PathFor(key);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length is < 44 or > MaximumBytes) return null;
            var bytes = new byte[(int)stream.Length];
            stream.ReadExactly(bytes);
            var payload = bytes.AsSpan(32);
            if (!CryptographicOperations.FixedTimeEquals(bytes.AsSpan(0, 32), SHA256.HashData(payload))) return null;
            using var reader = new BinaryReader(new MemoryStream(bytes, 32, bytes.Length - 32, false));
            if (reader.ReadInt32() != Magic) return null;
            var count = reader.ReadInt32();
            if (count is < 1 or > 16) return null;
            var pieces = new Vector2[count][];
            var total = 0;
            for (var i = 0; i < count; i++)
            {
                var vertices = reader.ReadInt32();
                total += vertices;
                if (vertices is < 3 or > 64 || total > 128) return null;
                var polygon = new Vector2[vertices];
                for (var j = 0; j < vertices; j++)
                {
                    var point = new Vector2(reader.ReadSingle(), reader.ReadSingle());
                    if (!point.IsFinite()) return null;
                    polygon[j] = point;
                }
                if (!AsteroidColliderBuilder.IsUsableConvexPiece(polygon)) return null;
                pieces[i] = polygon;
            }
            return reader.BaseStream.Position == reader.BaseStream.Length ? pieces : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    internal void Write(string key, Vector2[][] pieces)
    {
        string? staging = null;
        try
        {
            var target = PathFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            var payload = Encode(pieces);
            staging = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(SHA256.HashData(payload));
                stream.Write(payload);
                stream.Flush(true);
            }
            try { File.Move(staging, target); }
            catch (IOException) when (File.Exists(target))
            {
                var winner = Read(key);
                if (winner == null || !Encode(winner).AsSpan().SequenceEqual(payload))
                    File.Move(staging, target, true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        finally
        {
            if (staging != null)
                try { File.Delete(staging); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static string GeometryChecksum(Vector2[][] pieces) => Convert.ToHexString(SHA256.HashData(Encode(pieces)));

    private static byte[] Encode(Vector2[][] pieces)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(pieces.Length);
        foreach (var polygon in pieces)
        {
            writer.Write(polygon.Length);
            foreach (var point in polygon) { writer.Write(point.X); writer.Write(point.Y); }
        }
        writer.Flush();
        return stream.ToArray();
    }

    internal static string ComputeKey(AsteroidAppearanceDefinition entry, string imageHash, string engine, string profile)
    {
        var key = new StringBuilder(profile).Append('|').Append(engine).Append('|').Append(imageHash).Append('|').Append(entry.Identity);
        Append(entry.Rect.Position.X); Append(entry.Rect.Position.Y); Append(entry.Rect.Size.X); Append(entry.Rect.Size.Y);
        Append(entry.PackingRotationDegrees);
        foreach (var cell in entry.FootprintCells) { Append(cell.X); Append(cell.Y); }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key.ToString())));
        void Append(int value) => key.Append('|').Append(value.ToString(CultureInfo.InvariantCulture));
    }

    private string PathFor(string key)
    {
        if (key.Length != 64) throw new ArgumentException("Expected a SHA256 cache key.");
        foreach (var c in key)
            if (!char.IsAsciiHexDigit(c)) throw new ArgumentException("Expected a SHA256 cache key.");
        return Path.Combine(root, key, "geometry.bin");
    }
}
