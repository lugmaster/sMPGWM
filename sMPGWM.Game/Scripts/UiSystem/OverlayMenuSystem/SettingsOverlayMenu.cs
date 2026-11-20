using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.UiSystem.SharedUiSystems.KeyBindingSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class SettingsOverlayMenu : GameOverlayMenu
{
    protected override string ScreenTitle => "Settings";
    internal KeyBindingMenuController KeyBindingMenuController => GetNode<KeyBindingMenuController>("CenterContainer/MenuPanel/MarginContainer/RootContent/ContentContainer/SettingsTabMenu/KeybindingMenuContainer");
    protected override void OnReady()
    {
        base.OnReady();
        KeyBindingMenuController.CaptureExcludedControl = GetNode<Godot.Control>("%CloseButton");
    }
}
