using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GameConfigSystem;

namespace sMPGWM.Scripts.UiSystem.SharedUiSystems.AudioMenuSystem;

public partial class AudioMenuController : VBoxContainer
{
    private HSlider _master = null!;
    private HSlider _music = null!;
    private HSlider _sound = null!;
    private Label _masterValue = null!;
    private Label _musicValue = null!;
    private Label _soundValue = null!;
    private Label _status = null!;
    private Button _save = null!;
    private AudioVolumes _draft;

    public override void _Ready()
    {
        _master = GetNode<HSlider>("Volumes/Master");
        _music = GetNode<HSlider>("Volumes/Music");
        _sound = GetNode<HSlider>("Volumes/Sound");
        _masterValue = GetNode<Label>("Volumes/MasterValue");
        _musicValue = GetNode<Label>("Volumes/MusicValue");
        _soundValue = GetNode<Label>("Volumes/SoundValue");
        _status = GetNode<Label>("Status");
        _save = GetNode<Button>("ActionsContainer/ApplyButton");

        _master.ValueChanged += Preview;
        _music.ValueChanged += Preview;
        _sound.ValueChanged += Preview;
        _save.Pressed += Save;
        GetNode<Button>("ActionsContainer/ResetDefaultsButton").Pressed += RestoreDefaults;
        SetVolumes(AudioSettings.Current);
    }

    public override void _ExitTree()
    {
        if (_draft != AudioSettings.Current) AudioSettings.Preview(AudioSettings.Current);
    }

    private void SetVolumes(AudioVolumes volumes)
    {
        _master.SetValueNoSignal(volumes.Master);
        _music.SetValueNoSignal(volumes.Music);
        _sound.SetValueNoSignal(volumes.Sound);
        Refresh(volumes);
    }

    private void Preview(double _)
    {
        Refresh(new AudioVolumes((int)_master.Value, (int)_music.Value, (int)_sound.Value));
        AudioSettings.Preview(_draft);
    }

    private void RestoreDefaults()
    {
        SetVolumes(AudioSettings.Defaults);
        AudioSettings.Preview(_draft);
    }

    private void Save()
    {
        var error = AudioSettings.Save(_draft);
        if (error != Error.Ok)
        {
            _status.Text = $"Could not save ({error}). Playback reverted to the saved levels. Press Save to retry.";
            return;
        }

        _save.Disabled = true;
        _status.Text = GameConfig.ReloadConfigOnStart
            ? "Audio settings saved. Startup reload is enabled, so the defaults will return on restart."
            : "Audio settings saved.";
    }

    private void Refresh(AudioVolumes volumes)
    {
        _draft = volumes;
        _masterValue.Text = $"{volumes.Master}%";
        _musicValue.Text = $"{volumes.Music}%";
        _soundValue.Text = $"{volumes.Sound}%";
        _save.Disabled = volumes == AudioSettings.Current;
        _status.Text = _save.Disabled
            ? "Set a volume to 0% to mute it."
            : "Previewing changes. Save to keep them or close Settings to discard them.";
    }
}
