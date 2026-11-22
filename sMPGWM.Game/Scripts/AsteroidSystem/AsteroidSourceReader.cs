using System;
using System.Buffers.Binary;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.AsteroidSystem;

internal static class AsteroidSourceReader
{
    internal const int MaximumDocumentBytes = 8 * 1024 * 1024;
    internal const int MaximumImageBytes = 128 * 1024 * 1024;
    internal const long MaximumBufferBytes = 256L * 1024 * 1024;

    internal static JObject ReadDefinition(CatalogueSource source) => FileLoader.LoadYamlBounded(
        source.UserPath, source.DefaultPath, source.SchemaPath, MaximumDocumentBytes);

    internal static Vector2I ReadImageSize(string path)
    {
        using var file = Open(ImageSourcePath(path), MaximumImageBytes, out _);
        return ReadPngSize(file.GetBuffer(24), path);
    }

    internal static byte[] ReadImage(string path, long availableBytes = MaximumImageBytes)
    {
        if (availableBytes < 24) throw new ArgumentException($"{path}: accounted asteroid buffers exceed 256 MiB.");
        using var file = Open(ImageSourcePath(path), (int)Math.Min(MaximumImageBytes, availableBytes), out var length);
        var header = file.GetBuffer(24);
        ReadPngSize(header, path);
        file.Seek(0);
        var bytes = file.GetBuffer((long)length);
        if ((ulong)bytes.LongLength != length || file.GetLength() != length)
            throw new ArgumentException($"{path}: PNG source length changed while reading.");
        return bytes;
    }

    private static string ImageSourcePath(string path) => FileAccess.FileExists(path) ? path : path + ".bytes";

    internal static Vector2I ReadPngSize(ReadOnlySpan<byte> header, string identity)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        if (header.Length < 24 || !header[..16].SequenceEqual(signature))
            throw new ArgumentException($"{identity}: expected PNG signature and IHDR.");
        var width = BinaryPrimitives.ReadUInt32BigEndian(header[16..20]);
        var height = BinaryPrimitives.ReadUInt32BigEndian(header[20..24]);
        if (width is 0 or > 8192 || height is 0 or > 8192 || (long)width * height > 16_777_216)
            throw new ArgumentException($"{identity}: PNG dimensions {width}x{height} exceed asteroid admission limits.");
        return new Vector2I((int)width, (int)height);
    }

    private static FileAccess Open(string path, int maximum, out ulong length)
    {
        var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) throw new ArgumentException($"{path}: required CPU-readable source is missing ({FileAccess.GetOpenError()}).");
        length = file.GetLength();
        if (length == 0 || length > (ulong)maximum)
        {
            file.Dispose();
            throw new ArgumentException($"{path}: source must contain 1..{maximum} bytes.");
        }
        return file;
    }
}
