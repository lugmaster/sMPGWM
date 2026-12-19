using Godot;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class PositionalSoundPool
{
    internal const int Capacity = 24;
    private const int MinimumPlaybackTicks = 15;
    private readonly (AudioStreamPlayer2D Player, double StartTick)[] _voices = new (AudioStreamPlayer2D, double)[Capacity];
    private int _next;
    internal long Drops { get; private set; }

    internal PositionalSoundPool(Node parent, string namePrefix)
    {
        for (var i = 0; i < _voices.Length; i++)
            _voices[i].Player = CreateVoice(parent, namePrefix + i);
    }

    internal static AudioStreamPlayer2D CreateVoice(Node parent, string name)
    {
        var voice = new AudioStreamPlayer2D { Name = name, MaxDistance = 1600, VolumeDb = -16, MaxPolyphony = 1 };
        parent.AddChild(voice);
        return voice;
    }

    internal void Bind(VfxEffectPool effects, PreparedSoundEffect sound) =>
        effects.Presented += origin => Play(sound, origin);

    internal void Play(PreparedSoundEffect sound, Vector2 origin, double? tick = null)
    {
        for (var i = 0; i < _voices.Length; i++)
        {
            ref var voice = ref _voices[_next];
            _next = (_next + 1) % _voices.Length;
            if (voice.Player.Playing && (!tick.HasValue || tick.Value - voice.StartTick < MinimumPlaybackTicks)) continue;
            Start(voice.Player, sound, origin);
            voice.StartTick = tick.GetValueOrDefault();
            return;
        }
        Drops++;
    }

    internal static void Start(AudioStreamPlayer2D voice, PreparedSoundEffect sound, Vector2 origin)
    {
        var (stream, pitch) = sound.Next();
        voice.Stop();
        voice.Stream = stream;
        voice.PitchScale = pitch;
        voice.GlobalPosition = origin;
        voice.Play();
    }

    internal void Clear()
    {
        _next = 0;
        foreach (var (player, _) in _voices)
        {
            player.Stop();
            player.Stream = null;
        }
    }
}
