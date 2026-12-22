using Godot;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Scripts.UiSystem.SharedUiSystems.SettingsMenuSystem;

public partial class SettingsMenuController : TabContainer
{
    private CheckButton _weaponRange = null!;
    private CheckButton _radarRange = null!;
    private Label _status = null!;
    private Button _save = null!;

    private RangeSettings Draft => new(_weaponRange.ButtonPressed, _radarRange.ButtonPressed);

    public override void _Ready()
    {
        _weaponRange = GetNode<CheckButton>("Game/PlayerWeaponRange");
        _radarRange = GetNode<CheckButton>("Game/PlayerRadarRange");
        _status = GetNode<Label>("Game/Status");
        _save = GetNode<Button>("Game/ActionsContainer/ApplyButton");

        _weaponRange.Toggled += _ => Refresh();
        _radarRange.Toggled += _ => Refresh();
        _save.Pressed += Save;
        GetNode<Button>("Game/ActionsContainer/ResetDefaultsButton").Pressed += () => SetRanges(RangeSettings.Defaults);
        SetRanges(RangeSettings.Current);
    }

    private void SetRanges(RangeSettings settings)
    {
        _weaponRange.SetPressedNoSignal(settings.ShowPlayerWeaponRange);
        _radarRange.SetPressedNoSignal(settings.ShowPlayerRadarRange);
        Refresh();
    }

    private void Refresh()
    {
        _save.Disabled = Draft == RangeSettings.Current;
        _status.Text = _save.Disabled ? string.Empty : "Save to apply changes or close Settings to discard them.";
    }

    private void Save()
    {
        var error = Draft.Save();
        if (error != Error.Ok)
        {
            _status.Text = $"Could not save game settings ({error}). Press Save to retry.";
            return;
        }

        _save.Disabled = true;
        _status.Text = GameConfig.ReloadConfigOnStart
            ? "Game settings saved. Startup reload is enabled, so the defaults will return on restart."
            : "Game settings saved.";
    }
}
