using System;
using Godot;

namespace sMPGWM.Scripts.VfxSystem;

internal static class ShieldMask
{
    private const int GlowMargin = 8;

    internal static ImageTexture Create(Image hull, int padding)
    {
        var margin = Vector2I.One * (padding + GlowMargin);
        var size = hull.GetSize() + margin * 2;
        hull.Convert(Image.Format.Rgba8);
        using var padded = Image.CreateEmpty(size.X, size.Y, false, Image.Format.Rgba8);
        padded.BlitRect(hull, new Rect2I(Vector2I.Zero, hull.GetSize()), margin);
        using var mask = new Bitmap();
        mask.CreateFromImageAlpha(padded, .5f);
        // Grow the entire silhouette before measuring its edge so overlapping wings share a rim.
        mask.GrowMask(padding, new Rect2I(Vector2I.Zero, size));
        using var merged = mask.ConvertToImage();
        var pixels = merged.GetData();
        var distances = new float[pixels.Length];
        Array.Fill(distances, 16f);
        Sweep(pixels, distances, size.X, 1);
        Sweep(pixels, distances, size.X, -1);
        for (var i = 0; i < pixels.Length; i++)
            if (pixels[i] == 0) distances[i] = -distances[i];
        // Soften the stair steps of the bitmap without blurring the shader's rim.
        for (var y = 1; y < size.Y - 1; y++)
        for (var x = 1; x < size.X - 1; x++)
        {
            var i = y * size.X + x;
            var signed = .5f * distances[i] + .125f * (distances[i - 1] + distances[i + 1] +
                distances[i - size.X] + distances[i + size.X]);
            pixels[i] = (byte)MathF.Round((.5f + signed / 32f) * 255f);
        }
        using var field = Image.CreateFromData(size.X, size.Y, false, Image.Format.R8, pixels);
        return ImageTexture.CreateFromImage(field);
    }

    // Two chamfer passes approximate distance to the merged boundary in sprite pixels.
    private static void Sweep(byte[] mask, float[] distances, int width, int step)
    {
        var row = step * width;
        for (var start = width; start < mask.Length - width; start += width)
        for (var x = 1; x < width - 1; x++)
        {
            var i = step > 0 ? start + x : mask.Length - 1 - start - x;
            var previous = i - row;
            if (mask[i] != mask[i - step] || mask[i] != mask[previous])
                distances[i] = .5f;
            else
            {
                var axis = MathF.Min(distances[i - step], distances[previous]) + 1f;
                var diagonal = MathF.Min(distances[previous - 1], distances[previous + 1]) + 1.414214f;
                distances[i] = MathF.Min(distances[i], MathF.Min(axis, diagonal));
            }
        }
    }
}
