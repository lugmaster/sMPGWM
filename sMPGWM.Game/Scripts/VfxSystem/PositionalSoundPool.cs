using Godot;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class PositionalSoundPool
{
    internal const int Capacity = 24;
    private const int MinimumPlaybackTicks = 15;
    internal const float MaxDistance = 1600;
    private const float BandWidth = MaxDistance / 4;
    private readonly Viewport _viewport;
    private readonly StringName _bus;
    private readonly (AudioStreamPlayer2D Player, double StartTick, Vector2 Origin)[] _voices =
        new (AudioStreamPlayer2D, double, Vector2)[Capacity];
    private SoundPoolMetrics _metrics = new(Capacity);
    private int _next;
    internal long Drops => _metrics.Dropped;
    internal SoundPoolMetrics Metrics => _metrics;

    internal PositionalSoundPool(Node parent, string namePrefix, StringName bus, float gainDb = 0)
    {
        _bus = bus;
        _viewport = parent.GetViewport();
        for (var i = 0; i < _voices.Length; i++)
            _voices[i].Player = CreateVoice(parent, namePrefix + i, bus, gainDb);
    }

    internal static AudioStreamPlayer2D CreateVoice(Node parent, string name, StringName bus, float gainDb = 0)
    {
        var voice = new AudioStreamPlayer2D
        {
            Name = name,
            Bus = bus,
            MaxDistance = MaxDistance,
            VolumeDb = -16 + gainDb,
            MaxPolyphony = 1
        };
        parent.AddChild(voice);
        return voice;
    }

    internal void Bind(VfxEffectPool effects, PreparedSoundEffect sound) =>
        effects.Presented += origin => Play(sound, origin);

    internal static Vector2 ListenerPosition(Viewport viewport) =>
        viewport.GetAudioListener2D()?.GlobalPosition ??
        viewport.CanvasTransform.AffineInverse() * viewport.GetVisibleRect().GetCenter();

    internal void Play(PreparedSoundEffect sound, Vector2 origin, double? tick = null, StringName? bus = null)
    {
        var listener = ListenerPosition(_viewport);
        var distance = listener.DistanceTo(origin);
        if (distance >= MaxDistance) { _metrics.Culled++; return; }

        // A nearer band may interrupt a distant volley. Within one band, let new sounds play out.
        var band = (int)(distance / BandWidth);
        var farthest = band;
        var selected = -1;
        var idle = -1;
        var playing = 0;
        for (var i = 0; i < _voices.Length; i++)
        {
            var index = (_next + i) % _voices.Length;
            ref readonly var voice = ref _voices[index];
            if (!voice.Player.Playing)
            {
                if (idle < 0) idle = index;
                if (_metrics.HighWater == Capacity) break;
                continue;
            }
            playing++;
            if (idle >= 0) continue;
            var other = (int)(listener.DistanceTo(voice.Origin) / BandWidth);
            if (other > farthest || selected < 0 && other == band &&
                tick.HasValue && tick.Value - voice.StartTick >= MinimumPlaybackTicks)
            {
                selected = index;
                farthest = other;
            }
        }
        bus ??= _bus;
        if (idle >= 0)
        {
            selected = idle;
            if (playing >= _metrics.HighWater) _metrics.HighWater = playing + 1;
        }
        else if (selected < 0) { _metrics.RecordDrop(bus); return; }
        else if (!tick.HasValue || tick.Value - _voices[selected].StartTick < MinimumPlaybackTicks)
            _metrics.Preempted++;
        Start(_voices[selected].Player, sound, origin, bus);
        _voices[selected].StartTick = tick.GetValueOrDefault();
        _voices[selected].Origin = origin;
        _next = (selected + 1) % _voices.Length;
    }

    internal static void Start(AudioStreamPlayer2D voice, PreparedSoundEffect sound, Vector2 origin, StringName? bus = null)
    {
        var (stream, pitch) = sound.Next();
        voice.Stop();
        if (bus != null) voice.Bus = bus;
        voice.Stream = stream;
        voice.PitchScale = pitch;
        voice.GlobalPosition = origin;
        voice.Play();
    }

    internal void Clear()
    {
        _next = 0;
        foreach (var (player, _, _) in _voices)
        {
            player.Stop();
            player.Stream = null;
        }
    }
}
