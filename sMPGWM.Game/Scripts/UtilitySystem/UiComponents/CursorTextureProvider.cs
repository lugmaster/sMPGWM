using System;
using Godot;
using sMPGWM.Scripts.UiSystem.HudSystem;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

internal sealed class CursorTextureProvider : IDisposable
{
    internal Texture2D Default { get; } = Load("cursor_none");
    internal Texture2D Disabled { get; } = Load("cursor_disabled");
    internal ImageTexture Red { get; }
    internal ImageTexture LightBlue { get; }

    private static Texture2D Load(string name) => ResourceLoader.Load<Texture2D>($"res://assets/ui/cursors/{name}.png")
        ?? throw new InvalidOperationException($"Could not load cursor: {name}");

    internal static Texture2D LoadCrosshair() => Load("crosshair");

    internal CursorTextureProvider()
    {
        using var source = LoadCrosshair().GetImage();
        if (source.IsCompressed() && source.Decompress() != Error.Ok)
            throw new InvalidOperationException("Could not decompress crosshair cursor.");
        Red = Tint(source, Colors.Red);
        LightBlue = Tint(source, ShipRelationPalette.Allied);
    }

    private static ImageTexture Tint(Image source, Color color)
    {
        using var image = (Image)source.Duplicate();
        image.Convert(Image.Format.Rgba8);
        for (var y = 0; y < image.GetHeight(); y++)
            for (var x = 0; x < image.GetWidth(); x++)
                image.SetPixel(x, y, image.GetPixel(x, y) * color);
        return ImageTexture.CreateFromImage(image);
    }

    public void Dispose()
    {
        Red.Dispose();
        LightBlue.Dispose();
    }
}
