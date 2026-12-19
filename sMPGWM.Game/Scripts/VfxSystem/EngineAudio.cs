using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class EngineAudio
{
    private const float FadeSeconds = .15f;
    private static readonly float RemoteGain = Mathf.DbToLinear(-6f);
    private readonly (FlightState State, AudioStreamPlayer2D Voice, PreparedSoundEffect Sound, float Gain, float Power)[] _loops;
    private bool _locallyControlled;

    internal EngineAudio(Node2D parent, ShipDefinition ship)
    {
        var assets = VfxAssetProvider.Current;
        var definition = ship.Presentation;
        var gainDb = AudioSettings.EngineGainDb;
        if (ship.Enemy == null) gainDb += AudioSettings.PlayerEngineTrimDb;
        var cruise = (FlightState.FlyingMaxSpeed, CreateVoice("EngineCruising"),
            assets.GetSound(definition.EngineCruising), Mathf.DbToLinear(-22 + gainDb), 0f);
        _loops = definition.EngineMode == EngineMode.Simple ? [cruise] :
        [
            (FlightState.Idle, CreateVoice("EngineIdle"),
                assets.GetSound(definition.EngineIdle!), Mathf.DbToLinear(-25 + gainDb), 0),
            (FlightState.Accelerating, CreateVoice("EngineAccelerating"),
                assets.GetSound(definition.EngineAccelerating!), Mathf.DbToLinear(-18 + gainDb), 0),
            cruise,
            (FlightState.Afterburning, CreateVoice("EngineAfterburner"),
                assets.GetSound(definition.EngineAfterburner!), Mathf.DbToLinear(-17 + gainDb), 0)
        ];

        AudioStreamPlayer2D CreateVoice(string name) => PositionalSoundPool.CreateVoice(parent, name, AudioSettings.EnginesBus);
    }

    internal void Update(FlightState? state, double delta, bool locallyControlled, bool maneuvering = false)
    {
        var mixChanged = _locallyControlled != locallyControlled;
        _locallyControlled = locallyControlled;
        var gain = locallyControlled ? 1f : RemoteGain;
        var step = state == null && !maneuvering ? 1f : (float)delta / FadeSeconds;
        for (var i = 0; i < _loops.Length; i++)
        {
            ref var loop = ref _loops[i];
            var active = state == loop.State || maneuvering && loop.State == FlightState.FlyingMaxSpeed;
            var power = Mathf.MoveToward(loop.Power, active ? 1f : 0f, step);
            if (power == loop.Power && (!mixChanged || power == 0)) continue;
            var voice = loop.Voice;
            if (power == 0)
            {
                voice.Stop();
                voice.Stream = null;
            }
            else
            {
                voice.VolumeLinear = loop.Gain * gain * Mathf.Sqrt(power);
                if (loop.Power == 0)
                {
                    (voice.Stream, voice.PitchScale) = loop.Sound.Next();
                    voice.Play();
                }
            }
            loop.Power = power;
        }
    }
}
