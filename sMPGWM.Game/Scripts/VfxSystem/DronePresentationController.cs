using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal partial class DronePresentationController : Node2D
{
    internal const int Capacity = 128;
    private readonly DroneSwarm[] _swarms = new DroneSwarm[Capacity];
    private readonly int[] _slots = new int[Capacity];
    private DroneBatch _batch = null!;
    private DroneSoundPool _sounds = null!;
    private VfxAssetProvider _assets = null!;
    private Guid _session;
    private long _cutoff, _dropped;
    private double _localTick, _remoteTick;
    private int _count, _highWater;
    internal EffectPoolMetrics Metrics => new(Capacity, _count, _highWater, _dropped);

    internal void Initialize(VfxAssetProvider assets)
    {
        _assets = assets;
        _batch = new(this, assets, Capacity * DroneSwarm.Count);
        _sounds = new(this, assets.GetSound(GameplayDefinitions.Current.SoundEffects.Drones));
        for (var i = 0; i < Capacity; i++)
        {
            _slots[i] = i;
            _swarms[i] = new();
        }
    }

    internal void Enqueue(in AcceptedDroneLaunch launch, ShipController caster, ShipController target, bool local)
    {
        if (launch.Session != _session || _session == Guid.Empty || launch.Tick <= _cutoff ||
            _assets.GetDroneProfile(launch.ItemIndex) is not { } profile ||
            (local ? _localTick : _remoteTick) - launch.Tick >= profile.DurationTicks) return;
        for (var i = 0; i < _count; i++)
            if (_swarms[_slots[i]].Sequence == launch.Sequence) return;
        if (_count == Capacity) { _dropped++; return; }
        _swarms[_slots[_count++]].Start(launch, profile, caster, target, local);
        _highWater = Math.Max(_highWater, _count);
    }

    internal void Advance(double localTick, double remoteTick, ShipRuntime? observer)
    {
        if (_count == 0 || !double.IsFinite(localTick) || !double.IsFinite(remoteTick)) return;
        _localTick = Math.Max(_localTick, localTick);
        _remoteTick = Math.Max(_remoteTick, remoteTick);
        var view = GetCanvasTransform().AffineInverse() * GetViewportRect();
        _batch.BeginFrame(view);
        _sounds.BeginFrame();
        for (var i = _count - 1; i >= 0; i--)
        {
            var slot = _slots[i];
            var swarm = _swarms[slot];
            if (swarm.Present(swarm.Local ? _localTick : _remoteTick, observer, view, _batch, _sounds, slot)) continue;
            swarm.Release();
            _slots[i] = _slots[--_count];
            _slots[_count] = slot;
        }
        _batch.Flush();
        _sounds.EndFrame();
    }

    internal void Clear(long cutoff, Guid session)
    {
        _localTick = _remoteTick = _cutoff = cutoff;
        _session = session;
        while (_count > 0) _swarms[_slots[--_count]].Release();
        _batch?.Flush();
        _sounds?.Clear();
    }

    public override void _ExitTree() => Clear(long.MaxValue, Guid.Empty);
}
