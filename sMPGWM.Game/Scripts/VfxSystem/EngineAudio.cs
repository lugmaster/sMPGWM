using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class EngineAudio
{
    private const float FadeSeconds = .15f;
    private readonly (FlightState State, AudioStreamPlayer2D Voice, PreparedSoundEffect Sound, float Gain, float Power)[] _loops;

    internal EngineAudio(Node2D parent, ShipPresentationDefinition definition)
    {
        var assets = VfxAssetProvider.Current;
        var cruise = (FlightState.FlyingMaxSpeed, PositionalSoundPool.CreateVoice(parent, "EngineCruising"),
            assets.GetSound(definition.EngineCruising), Mathf.DbToLinear(-22), 0f);
        _loops = definition.EngineMode == EngineMode.Simple ? [cruise] :
        [
            (FlightState.Idle, PositionalSoundPool.CreateVoice(parent, "EngineIdle"),
                assets.GetSound(definition.EngineIdle!), Mathf.DbToLinear(-25), 0),
            (FlightState.Accelerating, PositionalSoundPool.CreateVoice(parent, "EngineAccelerating"),
                assets.GetSound(definition.EngineAccelerating!), Mathf.DbToLinear(-18), 0),
            cruise,
            (FlightState.Afterburning, PositionalSoundPool.CreateVoice(parent, "EngineAfterburner"),
                assets.GetSound(definition.EngineAfterburner!), Mathf.DbToLinear(-17), 0)
        ];
    }

    internal void Update(FlightState? state, double delta)
    {
        var step = state == null ? 1f : (float)delta / FadeSeconds;
        for (var i = 0; i < _loops.Length; i++)
        {
            ref var loop = ref _loops[i];
            var power = Mathf.MoveToward(loop.Power, state == loop.State ? 1f : 0f, step);
            if (power == loop.Power) continue;
            var voice = loop.Voice;
            if (power == 0)
            {
                voice.Stop();
                voice.Stream = null;
            }
            else
            {
                voice.VolumeLinear = loop.Gain * Mathf.Sqrt(power);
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
