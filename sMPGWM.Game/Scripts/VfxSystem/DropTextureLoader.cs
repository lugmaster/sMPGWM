using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class DropTextureLoader
{
    private const int MaxBytes = 4 * 1024 * 1024;
    private const int MaxDimension = 1024;
    private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.Ordinal);

    internal static bool IsValidPath(string path) => Regex.IsMatch(path,
        @"\A(?:res://assets/world/item_drops/|user://item_drops/[a-zA-Z0-9_-]+/)[^/\\:*?""<>|\x00-\x1f\x7f-\x9f]+\.[pP][nN][gG]\z");

    internal Texture2D Load(string path, string owner)
    {
        if (_textures.TryGetValue(path, out var cached)) return cached;
        var source = $"{owner} ({path})";
        if (!IsValidPath(path)) throw new InvalidOperationException($"{source}: invalid item drop PNG path.");
        Texture2D texture;
        if (path.StartsWith("user://", StringComparison.Ordinal))
            texture = LoadLoosePng(path, source);
        else
        {
            if (!ResourceLoader.Exists(path) || ResourceLoader.Load(path) is not Texture2D imported)
                throw new InvalidOperationException($"{source}: missing or invalid imported drop texture.");
            CheckSize(imported.GetWidth(), imported.GetHeight(), source);
            texture = imported;
        }
        _textures.Add(path, texture);
        return texture;
    }

    private static Texture2D LoadLoosePng(string path, string source)
    {
        using var root = DirAccess.Open("user://");
        if (root == null || root.IsLink("user://item_drops") || root.IsLink(path.GetBaseDir()) || root.IsLink(path))
            throw new InvalidOperationException($"{source}: expected a regular file inside the user item_drops directory.");
        using var file = FileAccess.Open(path, FileAccess.ModeFlags.Read);
        if (file == null) throw new InvalidOperationException($"{source}: cannot open PNG ({FileAccess.GetOpenError()}).");
        var length = file.GetLength();
        if (length is < 24 or > MaxBytes)
            throw new InvalidOperationException($"{source}: expected a PNG of at most {MaxBytes} bytes.");
        var bytes = file.GetBuffer((long)length);
        if ((ulong)bytes.Length != length || file.GetLength() != length)
            throw new InvalidOperationException($"{source}: PNG length changed while reading.");

        // Check IHDR before the decoder allocates a pixel buffer.
        ReadOnlySpan<byte> header = [137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13, 73, 72, 68, 82];
        if (!bytes.AsSpan().StartsWith(header))
            throw new InvalidOperationException($"{source}: invalid PNG signature or IHDR.");
        var width = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16));
        var height = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20));
        CheckSize(width, height, source);
        ReadOnlySpan<byte> end = [0, 0, 0, 0, 73, 69, 78, 68, 174, 66, 96, 130];
        if (!bytes.AsSpan().EndsWith(end))
            throw new InvalidOperationException($"{source}: incomplete PNG, missing or invalid IEND.");
        using var image = new Image();
        var error = image.LoadPngFromBuffer(bytes);
        if (error != Error.Ok || image.GetWidth() != width || image.GetHeight() != height)
            throw new InvalidOperationException($"{source}: PNG decode failed ({error}).");
        return ImageTexture.CreateFromImage(image);
    }

    private static void CheckSize(int width, int height, string source)
    {
        if (width is <= 0 or > MaxDimension || height is <= 0 or > MaxDimension)
            throw new InvalidOperationException($"{source}: PNG dimensions {width}x{height} must be 1..{MaxDimension} per axis.");
    }
}
