using Godot;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

[Tool]
public partial class UiIcon : Control
{
    private TextureRect? _textureRect;

    private Texture2D? _iconTexture;

    public IconSize IconSize { get; set; } = IconSize.Medium;

    public override void _EnterTree()
    {
        Logger.Trace($"{nameof(UiIcon)}.{nameof(_EnterTree)} called.");
        _textureRect = GetNodeOrNull<TextureRect>("IconTexture");
        if (_textureRect == null)
            Logger.Warning($"{nameof(UiIcon)}.{nameof(_EnterTree)} could not find optional node {nameof(TextureRect)} IconTexture.");
    }

    public override void _Ready()
    {
        Logger.Trace($"{nameof(UiIcon)}.{nameof(_Ready)} called.");
        ApplySize();
        UpdateTexture();
    }
    
    private void UpdateTexture()
    {
        if (_textureRect == null)
            return;

        _textureRect.Texture = _iconTexture;
    }

    protected void ApplySize()
    {
        var size = IconSize.Vector();
        CustomMinimumSize = size;
    }
    
    
}
