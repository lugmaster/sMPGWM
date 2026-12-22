using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

internal readonly record struct IconDecoration(Color Tint, Color Frame, Color InnerFrame = default,
    (bool Diamond, Color Color)[]? Markers = null)
{
    private static readonly Dictionary<(StyleBoxFlat Base, Color Tint), StyleBoxFlat> Backgrounds = new();
    private static readonly Dictionary<(Color Color, int Radius), StyleBoxFlat> Frames = new();
    private static readonly Color Outline = new("091017");

    internal void ApplyBackground(ClickableIcon icon)
    {
        icon.RemoveThemeStyleboxOverride("normal");
        icon.RemoveThemeStyleboxOverride("disabled");
        if (Tint.A == 0 || icon.GetThemeStylebox("normal") is not StyleBoxFlat original) return;
        var key = (original, Tint);
        if (!Backgrounds.TryGetValue(key, out var background))
        {
            background = (StyleBoxFlat)original.Duplicate();
            background.BgColor = original.BgColor.Blend(Tint);
            Backgrounds.Add(key, background);
        }
        icon.AddThemeStyleboxOverride("normal", background);
        icon.AddThemeStyleboxOverride("disabled", background);
    }

    internal void Draw(ClickableIcon icon)
    {
        if (Frame.A == 0) return;
        var bounds = new Rect2(Vector2.Zero, icon.Size);
        icon.DrawStyleBox(Border(Frame, 5), bounds);
        if (InnerFrame.A != 0) icon.DrawStyleBox(Border(InnerFrame, 3), bounds.Grow(-2));
        if (Markers == null) return;

        var center = new Vector2(7.5f, 7.5f);
        foreach (var (diamond, color) in Markers)
        {
            if (center.X + 6 > bounds.Size.X) break;
            if (diamond)
            {
                icon.DrawSetTransform(center, Mathf.Pi / 4);
                icon.DrawRect(new Rect2(-3, -3, 6, 6), Outline);
                icon.DrawRect(new Rect2(-2, -2, 4, 4), color);
                icon.DrawSetTransform(Vector2.Zero);
            }
            else
            {
                icon.DrawCircle(center, 3.5f, Outline);
                icon.DrawCircle(center, 2.5f, color);
            }
            center.X += 8;
        }
    }

    private static StyleBoxFlat Border(Color color, int radius)
    {
        if (Frames.TryGetValue((color, radius), out var border)) return border;
        border = new StyleBoxFlat { DrawCenter = false, BorderColor = color };
        border.SetBorderWidthAll(1);
        border.SetCornerRadiusAll(radius);
        Frames.Add((color, radius), border);
        return border;
    }
}
