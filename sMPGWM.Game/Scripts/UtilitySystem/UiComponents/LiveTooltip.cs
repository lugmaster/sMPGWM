using System;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

internal sealed class LiveTooltip(Func<string> format)
{
    private InventoryTooltip _popup;
    private string? _text;

    internal string Text => _text ??= format();

    internal GodotObject Create() => _popup.Create(Text);

    internal void Invalidate()
    {
        _text = null;
        if (_popup.Active is Label label) label.Text = Text;
    }
}
