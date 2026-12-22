using System;
using Godot;
using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.AudioSystem;

internal sealed partial class MusicPlayer : AbstractSingleton<MusicPlayer>
{
    private static readonly ContextLogger Log = new(nameof(MusicPlayer));
    private AudioStreamPlaybackInteractive? _playback;
    private MusicCategory _category = MusicCategory.Intro;
    private NetworkManager? _network;
    private CombatMusic? _combat;

    protected override void OnReady()
    {
        SetProcess(false);
        try
        {
            var stream = MusicLibrary.Load();
            var player = new AudioStreamPlayer
            {
                Name = "Music", Bus = AudioSettings.MusicBus, Stream = stream,
                VolumeLinear = AudioSettings.MusicGainLinear
            };
            AddChild(player);
            player.Play();
            _playback = (AudioStreamPlaybackInteractive)player.GetStreamPlayback();
        }
        catch (Exception error)
        {
            Log.Error($"Music disabled. Check {MusicLibrary.Source.UserPath}. {error.Message}", error);
        }
    }

    internal void SetSession(NetworkManager? network)
    {
        if (_playback == null || _network == network) return;
        if (_network != null)
        {
            _network.ShotReceived -= _combat!.OnShot;
            _network.ProjectileReceived -= _combat.OnProjectile;
            _combat = null;
        }
        _network = network;
        if (network != null)
        {
            _combat = new CombatMusic(network.GameWorld);
            network.ShotReceived += _combat.OnShot;
            network.ProjectileReceived += _combat.OnProjectile;
        }
        SetProcess(network != null);
        SwitchTo(network == null ? MusicCategory.Intro : MusicCategory.Peaceful);
    }

    public override void _Process(double delta) => SwitchTo(_combat!.Advance(delta));

    private void SwitchTo(MusicCategory category)
    {
        if (_category == category) return;
        _category = category;
        _playback!.SwitchToClip((int)category);
    }

    protected override void OnExitTree() => SetSession(null);
}
