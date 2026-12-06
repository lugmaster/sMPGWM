using System;
using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ToolSystem;

namespace sMPGWM.Scripts.VfxSystem;

public partial class ToolPresentationController : Node2D
{
    public const int Capacity = 192;
    private VfxEffectPool? _pool;
    private readonly NetworkSystem.ShotSequenceWindow _sequences = new();
    private Guid _session;
    private double _localTick, _remoteTick;
    private bool _initialized;
    public long CapacityDrops => _pool?.Metrics.Dropped ?? 0;
    public int ActiveCount => _pool?.ActiveCount ?? 0;
    public EffectPoolMetrics Metrics => _pool?.Metrics ?? default;

    public void Initialize()
    {
        if (_initialized) throw new InvalidOperationException("Tool presentation already initialized.");
        _pool = new VfxEffectPool(this, Capacity, VfxEffectKind.ToolBeam, 1,
            VfxAssetProvider.Current.ToolBeam, namePrefix: "ToolEffect");
        _initialized = true;
    }

    public void Enqueue(AcceptedToolPulse pulse, bool local)
    {
        if (!_initialized || !ToolPulseCodec.IsValid(pulse) || pulse.Session != _session) return;
        var now = local ? _localTick : _remoteTick;
        if (now >= pulse.Tick + pulse.DurationTicks ||
            !_sequences.Accept(pulse.Session, pulse.Item, pulse.Sequence, pulse.Tick, (long)now)) return;
        var effect = _pool!.Acquire(pulse.Tick / 60d, now / 60, local, pulse.Origin,
            (pulse.Endpoint - pulse.Origin).Angle(), pulse.DurationTicks / 60d);
        if (effect == null) return;
        ((ToolBeamEffect)effect.Node).SetPulse(pulse);
        _pool.Refresh(effect, now / 60);
    }

    public void Advance(double localTick, double remoteTick)
    {
        if (!_initialized || !double.IsFinite(localTick) || !double.IsFinite(remoteTick)) return;
        _localTick = Math.Max(_localTick, localTick);
        _remoteTick = Math.Max(_remoteTick, remoteTick);
        _pool!.Advance(_localTick / 60, _remoteTick / 60);
    }

    public void Clear(long cutoff, Guid session)
    {
        _session = session;
        _localTick = _remoteTick = cutoff;
        _sequences.Clear(session, cutoff);
        _pool?.Clear();
    }

    public override void _ExitTree() => Clear(long.MaxValue, Guid.Empty);
}
