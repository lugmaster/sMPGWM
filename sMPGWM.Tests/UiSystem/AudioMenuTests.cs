using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.UiSystem.SharedUiSystems.AudioMenuSystem;
using sMPGWM.Scripts.UiSystem.SharedUiSystems.SettingsMenuSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class AudioMenuTests
{
    [Test]
    public void LivePreviewSurvivesTabChangesAndClosingSettingsRestoresSavedVolumes()
    {
        var saved = AudioSettings.Current;
        var settings = OpenSettings();
        try
        {
            var menu = settings.GetNode<AudioMenuController>("Audio");
            var save = menu.GetNode<Button>("ActionsContainer/ApplyButton");
            Assert.That(save.Disabled, Is.True);
            AssertControls(menu, saved);

            var draft = new AudioVolumes(saved.Master == 34 ? 72 : 34, 0, 57);
            menu.GetNode<HSlider>("Volumes/Master").Value = draft.Master;
            menu.GetNode<HSlider>("Volumes/Music").Value = draft.Music;
            menu.GetNode<HSlider>("Volumes/Sound").Value = draft.Sound;
            Assert.That(save.Disabled, Is.False);
            AssertMix(draft);
            Assert.That(AudioSettings.Current, Is.EqualTo(saved));

            settings.CurrentTab = 0;
            settings.CurrentTab = 1;
            AssertControls(menu, draft);
            AssertMix(draft);
            settings.CurrentTab = 0;
        }
        finally
        {
            settings.Free();
        }
        AssertMix(saved);
    }

    [Test]
    public void RestoreDefaultsPreviewsUntilSaved()
    {
        var saved = AudioSettings.Current;
        Assert.That(AudioSettings.Defaults, Is.EqualTo(new AudioVolumes(100, 100, 100)));
        var settings = OpenSettings();
        try
        {
            var menu = settings.GetNode<AudioMenuController>("Audio");
            var save = menu.GetNode<Button>("ActionsContainer/ApplyButton");
            menu.GetNode<HSlider>("Volumes/Music").Value = 50;
            var sound = 0;
            while (sound == saved.Sound || sound == AudioSettings.Defaults.Sound) sound++;
            var draft = saved with { Music = 50, Sound = sound };
            menu.GetNode<HSlider>("Volumes/Sound").Value = sound;
            AssertMix(draft);
            save.EmitSignal(BaseButton.SignalName.Pressed);
            Assert.That(AudioSettings.Current, Is.EqualTo(draft));
            Assert.That(save.Disabled, Is.True);

            menu.GetNode<Button>("ActionsContainer/ResetDefaultsButton").EmitSignal(BaseButton.SignalName.Pressed);
            AssertControls(menu, AudioSettings.Defaults);
            AssertMix(AudioSettings.Defaults);
            Assert.That(AudioSettings.Current, Is.EqualTo(draft));
            Assert.That(save.Disabled, Is.False);
            save.EmitSignal(BaseButton.SignalName.Pressed);
            Assert.That(AudioSettings.Current, Is.EqualTo(AudioSettings.Defaults));
            Assert.That(save.Disabled, Is.True);
        }
        finally
        {
            settings.Free();
            Assert.That(AudioSettings.Save(saved), Is.EqualTo(Error.Ok));
        }
    }

    private static SettingsMenuController OpenSettings()
    {
        var scene = GD.Load<PackedScene>("res://scenes/ui/menu/shared_menu/settings/settings_menu_container.tscn");
        var settings = scene.Instantiate<SettingsMenuController>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(settings);
        settings.CurrentTab = 1;
        return settings;
    }

    private static void AssertControls(AudioMenuController menu, AudioVolumes expected)
    {
        Assert.That(menu.GetNode<HSlider>("Volumes/Master").Value, Is.EqualTo(expected.Master));
        Assert.That(menu.GetNode<HSlider>("Volumes/Music").Value, Is.EqualTo(expected.Music));
        Assert.That(menu.GetNode<HSlider>("Volumes/Sound").Value, Is.EqualTo(expected.Sound));
        Assert.That(menu.GetNode<Label>("Volumes/MasterValue").Text, Is.EqualTo($"{expected.Master}%"));
        Assert.That(menu.GetNode<Label>("Volumes/MusicValue").Text, Is.EqualTo($"{expected.Music}%"));
        Assert.That(menu.GetNode<Label>("Volumes/SoundValue").Text, Is.EqualTo($"{expected.Sound}%"));
    }

    private static void AssertMix(AudioVolumes expected)
    {
        AssertVolume("Master", expected.Master);
        AssertVolume("Music", expected.Music);
        AssertVolume("Sound", expected.Sound);
    }

    private static void AssertVolume(string name, int percent)
    {
        var bus = AudioServer.GetBusIndex(name);
        Assert.That(bus, Is.GreaterThanOrEqualTo(0), name);
        Assert.That(AudioServer.IsBusMute(bus), Is.EqualTo(percent == 0), name);
        if (percent > 0) Assert.That(AudioServer.GetBusVolumeLinear(bus), Is.EqualTo(percent / 100f).Within(0.0001f), name);
    }
}
