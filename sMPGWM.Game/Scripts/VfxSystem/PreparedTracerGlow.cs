using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class PreparedTracerGlow(Texture2D texture, Rect2I sheet, Vector2I grid, TracerGlowStyle style, Shader shader)
{
    internal const string ShaderPath = "res://assets/shaders/tracer_glow.gdshader";
    private const int EnergyTail = 32, BulletTail = 12;
    internal ImageTexture Texture { get; } = new();
    internal ShaderMaterial Material { get; } = new() { Shader = shader };

    private readonly Vector2I _padding = style switch
    {
        TracerGlowStyle.Bullet => new Vector2I(BulletTail, 5),
        TracerGlowStyle.Shell => Vector2I.Zero,
        _ => new Vector2I(EnergyTail, 12)
    };

    private (long Width, long Height) PaddedSize =>
        (checked(sheet.Size.X + 2L * _padding.X * grid.X), checked(sheet.Size.Y + 2L * _padding.Y * grid.Y));

    internal long RequiredBytes(string field)
    {
        // The entire grid is baked, even when only some cells are animated.
        var (width, height) = PaddedSize;
        if (width > Image.MaxWidth || height > Image.MaxHeight || checked(width * height * 4L) > Array.MaxLength)
            throw new InvalidOperationException($"{field} ({texture.ResourcePath}) requires a {width} x {height} padded " +
                "tracer sheet exceeding the texture size limit. Reduce the region or grid dimensions.");
        return checked(width * height * 4L);
    }

    internal void Bake()
    {
        var (width, height) = PaddedSize;
        var size = new Vector2I(checked((int)width), checked((int)height));
        var cell = sheet.Size / grid;
        var padded = size / grid;
        using var source = texture.GetImage();
        if (source == null || source.IsCompressed() && source.Decompress() != Error.Ok)
            throw new InvalidOperationException("Cannot read tracer texture: " + texture.ResourcePath);
        source.Convert(Image.Format.Rgba8);
        source.PremultiplyAlpha();
        var pixels = new byte[checked(size.X * size.Y * 4)];
        for (var row = 0; row < grid.Y; row++)
        for (var col = 0; col < grid.X; col++)
        {
            var index = new Vector2I(col, row);
            using var frame = source.GetRegion(new(sheet.Position + index * cell, cell));
            var bounds = frame.GetUsedRect();
            if (!bounds.HasArea()) continue;
            var origin = index * padded;
            var art = frame.GetData();
            for (var y = 0; y < cell.Y; y++)
            {
                var dst = ((origin.Y + _padding.Y + y) * size.X + origin.X + _padding.X) * 4;
                Buffer.BlockCopy(art, y * cell.X * 4, pixels, dst, cell.X * 4);
            }
            bounds.Position += _padding;
            BakeLight(pixels, size.X, origin, padded, bounds, style);
        }
        using var image = Image.CreateFromData(size.X, size.Y, false, Image.Format.Rgba8, pixels);
        Texture.SetImage(image);
        var tint = style switch
        {
            TracerGlowStyle.Bullet => new Vector3(1, .6f, .12f),
            TracerGlowStyle.Shell => new Vector3(1, .32f, .055f),
            _ => AccentColor(pixels)
        };
        Material.SetShaderParameter("glow_color", tint);
    }

    private static Vector3 AccentColor(byte[] pixels)
    {
        // Use the strongest accent in the premultiplied art, ignoring white highlights.
        var tint = Vector3.One;
        var chroma = 0;
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var r = pixels[i];
            var g = pixels[i + 1];
            var b = pixels[i + 2];
            var peak = Math.Max(r, Math.Max(g, b));
            var range = peak - Math.Min(r, Math.Min(g, b));
            if (range <= chroma) continue;
            chroma = range;
            tint = new Vector3(r, g, b) / peak;
        }
        return tint;
    }

    private static void BakeLight(byte[] pixels, int stride, Vector2I origin, Vector2I padded, Rect2I bounds,
        TracerGlowStyle style)
    {
        // RGB keeps the original frame. Alpha carries the light intensity for the shared shader.
        var center = bounds.Position.Y + bounds.Size.Y * .5f;
        for (var y = 0; y < padded.Y; y++)
        {
            var dy = y + .5f - center;
            var dst = ((origin.Y + y) * stride + origin.X) * 4 + 3;
            for (var x = 0; x < padded.X; x++, dst += 4)
            {
                var back = bounds.End.X - (x + .5f);
                var light = style switch
                {
                    TracerGlowStyle.Bullet => Bullet(back, dy, bounds.Size.X),
                    TracerGlowStyle.Shell => Shell(back, dy),
                    _ => Energy(back, dy, bounds.Size)
                };
                pixels[dst] = (byte)(255 * MathF.Min(1, light));
            }
        }
    }

    private static float Energy(float back, float dy, Vector2I size)
    {
        var behind = back - MathF.Max(2, size.Y * .5f);
        var fade = 1 - Mathf.SmoothStep(0, size.X + EnergyTail, behind);
        var front = MathF.Max(0, -behind);
        var radius = 3f + .3f * size.Y;
        var width = (.8f + .16f * size.Y) * (.45f + .55f * fade);
        var halo = MathF.Exp(-.5f * (dy * dy + front * front) / (radius * radius));
        var streak = MathF.Exp(-.5f * (dy * dy + .25f * front * front) / (width * width));
        return fade * (.52f * halo * fade + .62f * streak);
    }

    private static float Bullet(float back, float dy, int length)
    {
        var head = back - 2;
        var tip = MathF.Exp(-.5f * (.16f * head * head + .67f * dy * dy));
        var taper = Mathf.SmoothStep(-1, 2, back) * (1 - Mathf.SmoothStep(2, length + BulletTail, back));
        var streak = MathF.Exp(-1.6f * dy * dy);
        var halo = MathF.Exp(-.18f * dy * dy);
        return .84f * tip + taper * (.44f * streak + .14f * halo);
    }

    private static float Shell(float back, float dy)
    {
        // The sparks move between frames. Measure the widening wake from the fixed nose.
        var nose = back - 2.25f;
        var flash = MathF.Exp(-.5f * (.24f * nose * nose + .32f * dy * dy));
        var body = back - 4;
        var halo = MathF.Exp(-.5f * (.055f * body * body + .085f * dy * dy));
        var wake = back - 8;
        var spread = 1 + .28f * MathF.Max(0, wake);
        var fade = Mathf.SmoothStep(0, 1, wake) * (1 - Mathf.SmoothStep(1, 17, wake));
        var trail = fade * MathF.Exp(-.5f * dy * dy / (spread * spread));
        return (flash + .27f * halo) * Mathf.SmoothStep(-5, -1, back) + .64f * trail;
    }
}
