using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.UiSystem.SharedUiSystems.KeyBindingSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class SettingsOverlayMenu : GameOverlayMenu
{
    protected override string ScreenTitle => "Settings";
    private KeyBindingMenuController _keyBindings = null!;
    internal bool IsCapturingInput => _keyBindings.IsCapturingInput;

    protected override void OnReady()
    {
        base.OnReady();
        _keyBindings = GetNode<KeyBindingMenuController>("%ContentContainer/SettingsTabMenu/Keybindings");
        _keyBindings.CaptureExcludedControl = GetNode<Godot.Control>("%CloseButton");
    }
}
