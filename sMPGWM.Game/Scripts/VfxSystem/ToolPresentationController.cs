using System;
using Godot;
using sMPGWM.Scripts.AudioSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ToolPresentationController : Node2D
{
    public const int Capacity = 192;
    private VfxEffectPool[] _pools = [];
    private PositionalSoundPool? _sounds;
    private readonly NetworkSystem.ShotSequenceWindow _sequences = new();
    private Guid _session;
    private double _localTick, _remoteTick;
    private bool _initialized;
    public SoundPoolMetrics AudioMetrics => _sounds?.Metrics ?? default;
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
        for (var i = 0; i < _pools.Length; i++)
        {
            var profile = assets.GetToolProfile(i);
            var pool = _pools[i] = new(this, Capacity, VfxEffectKind.ToolBeam, 1,
                namePrefix: $"ToolEffect{i}_", toolProfile: profile);
            if (profile.Audio is not { } sound) continue;
            _sounds ??= new PositionalSoundPool(this, "ToolVoice", AudioSettings.AbilitiesBus);
            _sounds.Bind(pool, sound);
        }
        _initialized = true;
    }

    public void Enqueue(AcceptedToolPulse pulse, bool local)
    {
        if (!_initialized || !ToolPulseCodec.IsValid(pulse, _pools.Length) || pulse.Session != _session) return;
        var now = local ? _localTick : _remoteTick;
        if (now >= pulse.Tick + pulse.DurationTicks ||
            !_sequences.Accept(pulse.Session, pulse.Item, pulse.Sequence, pulse.Tick, (long)now)) return;
        var pool = _pools[pulse.Profile];
        var seconds = now * SimulationTiming.DeltaSeconds;
        var effect = pool.Acquire(pulse.Tick * SimulationTiming.DeltaSeconds, seconds, local, pulse.Origin,
            (pulse.Endpoint - pulse.Origin).Angle(), pulse.DurationTicks * SimulationTiming.DeltaSeconds);
        if (effect == null) return;
        ((ToolBeamEffect)effect.Node).SetPulse(pulse);
        pool.Refresh(effect, seconds);
    }

    public void Advance(double localTick, double remoteTick)
    {
        if (!_initialized || !double.IsFinite(localTick) || !double.IsFinite(remoteTick)) return;
        _localTick = Math.Max(_localTick, localTick);
        _remoteTick = Math.Max(_remoteTick, remoteTick);
        var localSeconds = _localTick * SimulationTiming.DeltaSeconds;
        var remoteSeconds = _remoteTick * SimulationTiming.DeltaSeconds;
        foreach (var pool in _pools) pool.Advance(localSeconds, remoteSeconds);
    }

    public void Clear(long cutoff, Guid session)
    {
        _session = session;
        _localTick = _remoteTick = cutoff;
        _sequences.Clear(session, cutoff);
        if (!_initialized) return;
        foreach (var pool in _pools) pool.Clear();
        _sounds?.Clear();
    }

    public override void _ExitTree() => Clear(long.MaxValue, Guid.Empty);
}
