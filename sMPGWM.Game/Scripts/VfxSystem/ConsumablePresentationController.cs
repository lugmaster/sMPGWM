using System;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.VfxSystem;

internal partial class ConsumablePresentationController : Node2D
{
    internal const int DroneCapacity = 128;
    private readonly DroneSwarm[] _swarms = new DroneSwarm[DroneCapacity];
    private readonly int[] _slots = new int[DroneCapacity];
    private KitEffectPool _kits = null!;
    private DroneBatch _batch = null!;
    private DroneSoundPool _sounds = null!;
    private VfxAssetProvider _assets = null!;
    private Guid _session;
    private long _cutoff, _dropped;
    private double _localTick, _remoteTick;
    private int _count, _highWater;
    // TEST-SUPPORT: DRONE-POOL-METRICS-1
    // Tests: sMPGWM.Tests.ConsumablePresentationTests
    // Tests: sMPGWM.Tests.NetworkSystem.ConsumableUseTests
    internal EffectPoolMetrics DroneMetrics => new(DroneCapacity, _count, _highWater, _dropped);
    internal EffectPoolMetrics KitMetrics => _kits.Metrics;
    internal bool HasActiveEffects => _count != 0 || KitMetrics.Active != 0;

    internal void Initialize(VfxAssetProvider assets)
    {
        _assets = assets;
        _kits = new(this, assets);
        _batch = new(this, assets, DroneCapacity * DroneSwarm.Count);
        _sounds = new(this, assets.GetSound(GameplayDefinitions.Current.SoundEffects.Drones));
        for (var i = 0; i < DroneCapacity; i++)
        {
            _slots[i] = i;
            _swarms[i] = new();
        }
    }

    internal static bool VisibleTo(ShipController ship, ShipRuntime? observer) =>
        GodotObject.IsInstanceValid(ship) && !ship.IsQueuedForDeletion() && ship.IsVisibleInTree() &&
        (ship.LocallyControlled || ship.ShipRuntime.IsVisibleTo(observer));

    internal void Enqueue(in AcceptedConsumableUse use, ShipController caster, ShipController target, bool local)
    {
        if (use.Session != _session || _session == Guid.Empty || use.Tick <= _cutoff) return;
        var age = (local ? _localTick : _remoteTick) - use.Tick;
        if (_assets.GetKitColor(use.ItemIndex) is { } tint)
        {
            if (use.Caster == use.Target && caster == target && age < PreparedKitParticles.DurationTicks)
                _kits.Enqueue(use, caster, tint, local);
            return;
        }
        if (_assets.GetDroneProfile(use.ItemIndex) is not { } profile || age >= profile.DurationTicks) return;
        for (var i = 0; i < _count; i++)
            if (_swarms[_slots[i]].Sequence == use.Sequence) return;
        if (_count == DroneCapacity) { _dropped++; return; }
        _swarms[_slots[_count++]].Start(use, profile, caster, target, local);
        _highWater = Math.Max(_highWater, _count);
    }

    internal void Advance(double localTick, double remoteTick, ShipRuntime? observer)
    {
        if (!double.IsFinite(localTick) || !double.IsFinite(remoteTick)) return;
        _localTick = Math.Max(_localTick, localTick);
        _remoteTick = Math.Max(_remoteTick, remoteTick);
        _kits.Advance(_localTick, _remoteTick, observer);
        if (_count == 0) return;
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
        _kits?.Clear();
        while (_count > 0) _swarms[_slots[--_count]].Release();
        _batch?.Flush();
        _sounds?.Clear();
    }

    public override void _ExitTree() => Clear(long.MaxValue, Guid.Empty);
}
