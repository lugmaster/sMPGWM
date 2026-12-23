using System;
using Godot;
using sMPGWM.Scripts.AudioSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal sealed class PositionalSoundPool
{
    internal const int Capacity = 24;
    private const int MinimumPlaybackTicks = 15;
    internal const float MaxDistance = 1600;
    private const float BaseVolumeDb = -16;
    private const float BandWidth = MaxDistance / 4;
    private readonly Viewport _viewport;
    private readonly StringName _bus;
    private readonly (AudioStreamPlayer2D Player, double StartTick, Vector2 Origin, bool Local,
        PreparedSoundEffect? Sound, StringName? Bus, float GainDb)[] _voices =
        new (AudioStreamPlayer2D, double, Vector2, bool, PreparedSoundEffect?, StringName?, float)[Capacity];
    private SoundPoolMetrics _metrics = new(Capacity);
    private int _next;
    internal SoundPoolMetrics Metrics => _metrics;
    private int _minimumCombinedBand = int.MaxValue;

    internal PositionalSoundPool(Node parent, string namePrefix, StringName bus, bool combineDistant = false)
    {
        _bus = bus;
        if (combineDistant) _minimumCombinedBand = 1;
        _viewport = parent.GetViewport();
        for (var i = 0; i < _voices.Length; i++)
            _voices[i].Player = CreateVoice(parent, namePrefix + i, bus);
    }

    internal static AudioStreamPlayer2D CreateVoice(Node parent, string name, StringName bus)
    {
        var voice = new AudioStreamPlayer2D
        {
            Name = name,
            Bus = bus,
            MaxDistance = MaxDistance,
            VolumeDb = BaseVolumeDb,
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

    internal void Play(PreparedSoundEffect sound, Vector2 origin, double? tick = null, StringName? bus = null,
        bool local = false, float gainDb = 0)
    {
        var listener = ListenerPosition(_viewport);
        var distance = listener.DistanceTo(origin);
        bus ??= _bus;
        var targetHit = bus == AudioSettings.TargetHitsBus;
        if (!targetHit && distance >= MaxDistance) { _metrics.Culled++; return; }

        // A fresh local cue outranks every distance band for the minimum playback window.
        var band = local ? -1 : (int)(distance / BandWidth);
        var combine = band >= _minimumCombinedBand && tick.HasValue;
        var farthest = band;
        var selected = -1;
        var idle = -1;
        var playing = 0;
        for (var i = 0; i < _voices.Length; i++)
        {
            var index = (_next + i) % _voices.Length;
            ref readonly var voice = ref _voices[index];
            if (combine && voice.StartTick == tick && !voice.Local && voice.Origin == origin &&
                voice.Sound == sound && voice.Bus == bus && voice.GainDb == gainDb && voice.Player.Playing)
            {
                _metrics.Combined++;
                return;
            }
            if (idle >= 0 && _metrics.HighWater == Capacity) continue;
            if (!voice.Player.Playing)
            {
                if (idle < 0) idle = index;
                if (!combine && _metrics.HighWater == Capacity) break;
                continue;
            }
            playing++;
            if (idle >= 0) continue;
            var reusable = tick.HasValue && tick.Value - voice.StartTick >= MinimumPlaybackTicks;
            if (voice.Local && !reusable) continue;
            var other = (int)(listener.DistanceTo(voice.Origin) / BandWidth);
            if (other > farthest || selected < 0 && other == band && reusable)
            {
                selected = index;
                farthest = other;
            }
        }
        if (idle >= 0)
        {
            selected = idle;
            if (playing >= _metrics.HighWater) _metrics.HighWater = playing + 1;
        }
        else if (selected < 0) { _metrics.RecordDrop(bus); return; }
        else if (!tick.HasValue || tick.Value - _voices[selected].StartTick < MinimumPlaybackTicks)
            _metrics.Preempted++;
        ref var slot = ref _voices[selected];
        var player = slot.Player;
        if (slot.GainDb != gainDb) player.VolumeDb = BaseVolumeDb + gainDb;
        // Keep the hit at the target, with no more than 2.5 dB of distance loss at contact.
        if (targetHit || slot.Bus == AudioSettings.TargetHitsBus)
        {
            player.MaxDistance = targetHit ? Mathf.Max(MaxDistance, distance * 4) : MaxDistance;
            player.PanningStrength = targetHit ? .5f : 1f;
        }
        Start(player, sound, origin, bus);
        slot = (player, tick.GetValueOrDefault(), origin, local, sound, bus, gainDb);
        if (local) _metrics.LocalStarted++;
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

    // TEST-SUPPORT: REMOTE-AUDIO-GROUPING-1
    // Tests: sMPGWM.Tests.CombatAudioProbe
    // Tests: sMPGWM.Tests.CombatPresentationTests
    internal void IncludeNearbyRemoteCues() => _minimumCombinedBand = 0;

    // TEST-SUPPORT: REMOTE-AUDIO-ORIGINS-1
    // Tests: sMPGWM.Tests.CombatAudioProbe
    // Tests: sMPGWM.Tests.CombatPresentationTests
    internal int CopyRemoteOrigins(double tick, Span<Vector2> origins)
    {
        var count = 0;
        foreach (ref readonly var voice in _voices.AsSpan())
            if (!voice.Local && voice.StartTick == tick && voice.Player.Playing)
                origins[count++] = voice.Player.GlobalPosition;
        return count;
    }

    internal void Clear()
    {
        _next = 0;
        foreach (var voice in _voices)
        {
            voice.Player.Stop();
            voice.Player.Stream = null;
        }
    }
}
