using System;
using Godot;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ToolSystem;

using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests.VfxSystem;

// Frozen lifecycle baseline from 6bb3b9f9c9a768d8b7d90a947e0a95ca60a04be2; resource preparation is shared with the measured implementation.

public partial class BaselineToolPresentationController : Node2D
{
    public const int Capacity = 192;
    private readonly ToolBeamEffect[] _effects = new ToolBeamEffect[Capacity];
    private readonly AcceptedToolPulse[] _pulses = new AcceptedToolPulse[Capacity];
    private readonly bool[] _local = new bool[Capacity];
    private readonly sMPGWM.Scripts.NetworkSystem.ShotSequenceWindow _sequences = new();
    private Guid _session;
    private double _localTick, _remoteTick;
    private bool _initialized;
    public long CapacityDrops { get; private set; }
    public int ActiveCount { get; private set; }

    public void Initialize()
    {
        if (_initialized) throw new InvalidOperationException("Tool presentation already initialized.");
        var profile = VfxAssetProvider.Current.GetToolProfile(0);
        for (var i = 0; i < Capacity; i++)
        {
            var effect = _effects[i] = profile.Beam.Instantiate<ToolBeamEffect>();
            effect.Visible = false;
            effect.ProcessMode = ProcessModeEnum.Disabled;
            AddChild(effect);
            effect.Initialize(profile);
        }
        _initialized = true;
    }

    public void Enqueue(AcceptedToolPulse pulse, bool local)
    {
        if (!_initialized || !ToolPulseCodec.IsValid(pulse, 1) || pulse.Session != _session) return;
        var now = local ? _localTick : _remoteTick;
        if (now >= pulse.Tick + pulse.DurationTicks ||
            !_sequences.Accept(pulse.Session, pulse.Item, pulse.Sequence, pulse.Tick, (long)now)) return;
        for (var i = 0; i < Capacity; i++)
        {
            if (_pulses[i].Item != 0) continue;
            _pulses[i] = pulse;
            _local[i] = local;
            ActiveCount++;
            return;
        }
        CapacityDrops++;
    }

    public void Advance(double localTick, double remoteTick)
    {
        if (!_initialized || !double.IsFinite(localTick) || !double.IsFinite(remoteTick)) return;
        _localTick = Math.Max(_localTick, localTick);
        _remoteTick = Math.Max(_remoteTick, remoteTick);
        for (var i = 0; i < Capacity; i++)
        {
            var pulse = _pulses[i];
            if (pulse.Item == 0) continue;
            var now = _local[i] ? _localTick : _remoteTick;
            if (now < pulse.Tick) continue;
            if (now >= pulse.Tick + pulse.DurationTicks)
            {
                _effects[i].Visible = false;
                _pulses[i] = default;
                ActiveCount--;
                continue;
            }
            if (!_effects[i].Visible) _effects[i].SetPulse(pulse);
            _effects[i].SetPhase((float)((now - pulse.Tick) / pulse.DurationTicks));
        }
    }

    public void Clear(long cutoff, Guid session)
    {
        _session = session;
        _localTick = _remoteTick = cutoff;
        _sequences.Clear(session, cutoff);
        Array.Clear(_pulses);
        ActiveCount = 0;
        if (_initialized) for (var i = 0; i < Capacity; i++) _effects[i].Visible = false;
    }

    public override void _ExitTree() => Clear(long.MaxValue, Guid.Empty);
}
