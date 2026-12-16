using System;
using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ToolPresentationController : Node2D
{
    public const int Capacity = 192;
    private VfxEffectPool[] _pools = [];
    private AudioStreamPlayer2D[] _voices = [];
    private readonly NetworkSystem.ShotSequenceWindow _sequences = new();
    private Guid _session;
    private double _localTick, _remoteTick;
    private bool _initialized;
    public long CapacityDrops
    {
        get
        {
            long drops = 0;
            foreach (var pool in _pools) drops += pool.Metrics.Dropped;
            return drops;
        }
    }

    public int ActiveCount
    {
        get
        {
            var count = 0;
            foreach (var pool in _pools) count += pool.ActiveCount;
            return count;
        }
    }

    public EffectPoolMetrics Metrics(int profile) => _pools[profile].Metrics;

    public void Initialize(VfxAssetProvider assets)
    {
        if (_initialized) throw new InvalidOperationException("Tool presentation already initialized.");
        _pools = new VfxEffectPool[assets.ToolProfileCount];
        var hasAudio = false;
        for (var i = 0; i < _pools.Length; i++)
        {
            var profile = assets.GetToolProfile(i);
            var pool = _pools[i] = new(this, Capacity, VfxEffectKind.ToolBeam, 1,
                namePrefix: $"ToolEffect{i}_", toolProfile: profile);
            if (profile.Audio is not { } sound) continue;
            hasAudio = true;
            pool.Presented += origin => PlayPulse(sound, origin);
        }
        if (hasAudio)
        {
            _voices = new AudioStreamPlayer2D[24];
            for (var i = 0; i < _voices.Length; i++)
            {
                var voice = _voices[i] = new() { Name = "ToolVoice" + i, MaxDistance = 1600, VolumeDb = -16, MaxPolyphony = 1 };
                AddChild(voice);
            }
        }
        _initialized = true;
    }

    private void PlayPulse(AudioStream sound, Vector2 origin)
    {
        foreach (var voice in _voices)
        {
            if (voice.Playing) continue;
            voice.Stream = sound;
            voice.GlobalPosition = origin;
            voice.Play();
            return;
        }
    }

    public void Enqueue(AcceptedToolPulse pulse, bool local)
    {
        if (!_initialized || !ToolPulseCodec.IsValid(pulse, _pools.Length) || pulse.Session != _session) return;
        var now = local ? _localTick : _remoteTick;
        if (now >= pulse.Tick + pulse.DurationTicks ||
            !_sequences.Accept(pulse.Session, pulse.Item, pulse.Sequence, pulse.Tick, (long)now)) return;
        var pool = _pools[pulse.Profile];
        var effect = pool.Acquire(pulse.Tick / 60d, now / 60, local, pulse.Origin,
            (pulse.Endpoint - pulse.Origin).Angle(), pulse.DurationTicks / 60d);
        if (effect == null) return;
        ((ToolBeamEffect)effect.Node).SetPulse(pulse);
        pool.Refresh(effect, now / 60);
    }

    public void Advance(double localTick, double remoteTick)
    {
        if (!_initialized || !double.IsFinite(localTick) || !double.IsFinite(remoteTick)) return;
        _localTick = Math.Max(_localTick, localTick);
        _remoteTick = Math.Max(_remoteTick, remoteTick);
        foreach (var pool in _pools) pool.Advance(_localTick / 60, _remoteTick / 60);
    }

    public void Clear(long cutoff, Guid session)
    {
        _session = session;
        _localTick = _remoteTick = cutoff;
        _sequences.Clear(session, cutoff);
        if (!_initialized) return;
        foreach (var pool in _pools) pool.Clear();
        foreach (var voice in _voices)
        {
            voice.Stop();
            voice.Stream = null;
        }
    }

    public override void _ExitTree() => Clear(long.MaxValue, Guid.Empty);
}
