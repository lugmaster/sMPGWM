using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

[Tool]
public partial class UiIcon : Control
{
    private static readonly ContextLogger Log = new(nameof(UiIcon));

    private TextureRect? _textureRect;

    private Texture2D? _iconTexture;

    public IconSize IconSize { get; set; } = IconSize.Medium;

    public override void _EnterTree()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Resolving scene controls.");
        _textureRect = GetNodeOrNull<TextureRect>("IconTexture");
        if (_textureRect == null)
            Log.Debug("IconTexture is absent; using the scene without an icon texture.");
    }

    public override void _Ready()
    {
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
