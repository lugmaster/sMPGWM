using System;
using System.Collections.Generic;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

internal struct InventoryTooltip
{
    private Control? _content;

    internal readonly Control? Active =>
        GodotObject.IsInstanceValid(_content) && _content!.IsInsideTree() ? _content : null;

    internal GodotObject Create(string text, List<TooltipHighlight>? highlights = null, StyleBox? style = null, int? fontSize = null)
    {
        if (string.IsNullOrEmpty(text)) return null!;
        if (highlights == null)
            _content = new Label { Text = text, ThemeTypeVariation = "TooltipLabel" };
        else
        {
            var label = new RichTextLabel { FitContent = true, ScrollActive = false, AutowrapMode = TextServer.AutowrapMode.WordSmart };
            if (style != null) label.AddThemeStyleboxOverride("normal", style);
            label.AddThemeFontOverride("normal_font", label.GetThemeFont("font", "TooltipLabel"));
            label.AddThemeFontSizeOverride("normal_font_size", fontSize ?? label.GetThemeFontSize("font_size", "TooltipLabel"));
            label.AddThemeColorOverride("default_color", label.GetThemeColor("font_color", "TooltipLabel"));
            Update(label, text, highlights);
            _content = label;
        }
        _content.MouseFilter = Control.MouseFilterEnum.Ignore;
        _content.FocusMode = Control.FocusModeEnum.None;
        return _content;
    }

    internal static void Update(RichTextLabel label, string text, List<TooltipHighlight> highlights)
    {
        var font = label.GetThemeFont("normal_font");
        var size = label.GetThemeFontSize("normal_font_size");
        var width = font.GetMultilineStringSize(text, fontSize: size).X + label.GetThemeStylebox("normal").GetMinimumSize().X;
        label.CustomMinimumSize = new Vector2(Math.Min(420, MathF.Ceiling(width) + 2), 0);
        label.Clear();
        var start = 0;
        foreach (var span in highlights)
        {
            label.AddText(text[start..span.Start]);
            label.PushColor(span.Color);
            label.AddText(text[span.Start..span.End]);
            label.Pop();
            start = span.End;
        }
        label.AddText(text[start..]);
    }

    internal void Dismiss()
    {
        Active?.GetWindow().Hide();
        _content = null;
    }
}
