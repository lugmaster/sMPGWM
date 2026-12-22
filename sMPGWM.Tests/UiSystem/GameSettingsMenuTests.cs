using Godot;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameFlowSystem;
using sMPGWM.Scripts.UiSystem.SharedUiSystems.SettingsMenuSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class GameSettingsMenuTests
{
    [Test]
    public void PlayerSavePreservesConfigOnlyModeAndMultiplayerCompatibility()
    {
        var saved = RangeSettings.Current;
        var config = ConfigLoader.Instance;
        using var weapons = config.GetValue("ranges", "enemy_weapons");
        using var engagement = config.GetValue("ranges", "enemy_engagement");
        using var retreat = config.GetValue("ranges", "enemy_retreat");
        var checksum = ChecksumGenerator.Compute(config.CaptureValues());
        try
        {
            config.SetValue("ranges", "enemy_weapons", "selected_only");
            config.SetValue("ranges", "enemy_engagement", "off");
            config.SetValue("ranges", "enemy_retreat", "selected_only");
            var draft = new RangeSettings(!saved.ShowPlayerWeaponRange, !saved.ShowPlayerRadarRange);
            Assert.That(draft.Save(), Is.EqualTo(Error.Ok));
            using var file = new ConfigFile();
            Assert.That(file.Load(FilePaths.UserConfigPath), Is.EqualTo(Error.Ok));
            Assert.That(file.GetValue("ranges", "enemy_weapons").AsString(), Is.EqualTo("selected_only"));
            Assert.That(file.GetValue("ranges", "enemy_engagement").AsString(), Is.EqualTo("off"));
            Assert.That(file.GetValue("ranges", "enemy_retreat").AsString(), Is.EqualTo("selected_only"));
            config.SetValue("ranges", "player", file.GetValue("ranges", "player"));
            RangeSettings.Load(config);
            Assert.That(RangeSettings.Current, Is.EqualTo(draft));
            Assert.That(RangeSettings.EnemyWeapons, Is.EqualTo(EnemyRangeMode.SelectedOnly));
            Assert.That(RangeSettings.EnemyEngagement, Is.EqualTo(EnemyRangeMode.Off));
            Assert.That(RangeSettings.EnemyRetreat, Is.EqualTo(EnemyRangeMode.SelectedOnly));
            Assert.That(ChecksumGenerator.Compute(config.CaptureValues()), Is.EqualTo(checksum));
            config.SetValue("ranges", "enemy_retreat", "unknown");
            Assert.Throws<InvalidOperationException>(() => RangeSettings.Load(config));
            config.SetValue("ranges", "enemy_retreat", "all");
            config.SetValue("ranges", "enemy_engagement", "unknown");
            Assert.Throws<InvalidOperationException>(() => RangeSettings.Load(config));
            config.SetValue("ranges", "enemy_engagement", "all");
            config.SetValue("ranges", "enemy_weapons", "unknown");
            Assert.Throws<InvalidOperationException>(() => RangeSettings.Load(config));
        }
        finally
        {
            config.SetValue("ranges", "enemy_weapons", weapons);
            config.SetValue("ranges", "enemy_engagement", engagement);
            config.SetValue("ranges", "enemy_retreat", retreat);
            Assert.That(saved.Save(), Is.EqualTo(Error.Ok));
            RangeSettings.Load(config);
        }
    }

    [Test]
    public void SwitchingTabsKeepsTheDraftAndClosingDiscardsIt()
    {
        var saved = RangeSettings.Current;
        var settings = OpenSettings();
        try
        {
            var weapon = settings.GetNode<CheckButton>("Game/PlayerWeaponRange");
            var radar = settings.GetNode<CheckButton>("Game/PlayerRadarRange");
            var save = settings.GetNode<Button>("Game/ActionsContainer/ApplyButton");
            Assert.That(weapon.ButtonPressed, Is.EqualTo(saved.ShowPlayerWeaponRange));
            Assert.That(radar.ButtonPressed, Is.EqualTo(saved.ShowPlayerRadarRange));
            Assert.That(save.Disabled, Is.True);

            weapon.ButtonPressed = !saved.ShowPlayerWeaponRange;
            Assert.That(save.Disabled, Is.False);
            Assert.That(radar.ButtonPressed, Is.EqualTo(saved.ShowPlayerRadarRange));
            var gameTab = settings.CurrentTab;
            settings.CurrentTab = 0;
            settings.CurrentTab = gameTab;
            Assert.That(weapon.ButtonPressed, Is.EqualTo(!saved.ShowPlayerWeaponRange));
            Assert.That(RangeSettings.Current, Is.EqualTo(saved));
        }
        finally
        {
            settings.Free();
        }
        Assert.That(RangeSettings.Current, Is.EqualTo(saved));
    }

    [Test]
    public void SaveAppliesTheSwitchesAndRestoreDefaultsRequiresAnotherSave()
    {
        var saved = RangeSettings.Current;
        var defaults = RangeSettings.Defaults;
        var settings = OpenSettings();
        try
        {
            var weapon = settings.GetNode<CheckButton>("Game/PlayerWeaponRange");
            var radar = settings.GetNode<CheckButton>("Game/PlayerRadarRange");
            var save = settings.GetNode<Button>("Game/ActionsContainer/ApplyButton");
            var draft = new RangeSettings(!defaults.ShowPlayerWeaponRange, !saved.ShowPlayerRadarRange);
            weapon.ButtonPressed = draft.ShowPlayerWeaponRange;
            radar.ButtonPressed = draft.ShowPlayerRadarRange;
            Assert.That(RangeSettings.Current, Is.EqualTo(saved));
            Assert.That(save.Disabled, Is.False);
            save.EmitSignal(BaseButton.SignalName.Pressed);
            Assert.That(RangeSettings.Current, Is.EqualTo(draft));
            Assert.That(save.Disabled, Is.True);

            radar.ButtonPressed = saved.ShowPlayerRadarRange;
            Assert.That(save.Disabled, Is.False);
            save.EmitSignal(BaseButton.SignalName.Pressed);
            draft = draft with { ShowPlayerRadarRange = saved.ShowPlayerRadarRange };
            Assert.That(RangeSettings.Current, Is.EqualTo(draft));

            settings.GetNode<Button>("Game/ActionsContainer/ResetDefaultsButton").EmitSignal(BaseButton.SignalName.Pressed);
            Assert.That(weapon.ButtonPressed, Is.EqualTo(defaults.ShowPlayerWeaponRange));
            Assert.That(radar.ButtonPressed, Is.EqualTo(defaults.ShowPlayerRadarRange));
            Assert.That(RangeSettings.Current, Is.EqualTo(draft));
            Assert.That(save.Disabled, Is.False);
            save.EmitSignal(BaseButton.SignalName.Pressed);
            Assert.That(RangeSettings.Current, Is.EqualTo(defaults));
            Assert.That(save.Disabled, Is.True);
        }
        finally
        {
            settings.Free();
            Assert.That(saved.Save(), Is.EqualTo(Error.Ok));
        }
    }

    private static SettingsMenuController OpenSettings()
    {
        var scene = GD.Load<PackedScene>("res://scenes/ui/menu/shared_menu/settings/settings_menu_container.tscn");
        var settings = scene.Instantiate<SettingsMenuController>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(settings);
        settings.CurrentTab = settings.GetNode<Control>("Game").GetIndex();
        return settings;
    }
}
