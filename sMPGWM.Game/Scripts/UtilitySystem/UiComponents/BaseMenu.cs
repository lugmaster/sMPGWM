using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

public abstract partial class BaseMenu : Control
{
    private static readonly ContextLogger Log = new(nameof(BaseMenu));

    private Label _titleLabel = null!;

    protected abstract string ScreenTitle { get; }

    public sealed override void _EnterTree()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Resolving menu controls: screen={GetType().Name}.");
        _titleLabel = GetNode<Label>("%TitleLabel");
        OnEnterTree();
    }

    public sealed override void _Ready()
    {
        _titleLabel.Text = ScreenTitle;

        OnReady();

        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Menu ready: screen={GetType().Name}, title={ScreenTitle}.");
    }

    protected virtual void OnEnterTree()
    {
    }

    protected virtual void OnReady()
    {
        
    }
}
