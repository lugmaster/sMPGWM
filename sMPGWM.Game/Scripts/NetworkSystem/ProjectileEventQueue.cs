using System;
using Godot;
using sMPGWM.Scripts.ProjectileSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class ProjectileEventQueue
{
    private readonly ShotSequenceWindow _launches = new();
    private readonly ShotSequenceWindow _terminations = new();
    private readonly (ProjectileEvent Event, ShipController? Ship)[] _pending = new (ProjectileEvent, ShipController?)[ProjectilePool.Capacity * 2];
    private int _count;
    private Guid _session;
    private long _cutoff;
    internal int HighWater { get; private set; }
    internal long Drops { get; private set; }
    internal int BaselineCount { get; private set; } = -1;

    internal void Clear(Guid session, long cutoff)
    {
        _session = session;
        _cutoff = cutoff;
        Array.Clear(_pending, 0, _count);
        _count = 0;
        BaselineCount = -1;
        _launches.Clear(session, -1);
        _terminations.Clear(session, -1);
    }

    internal bool BeginBaseline(Guid session, long cutoff)
    {
        if (session != _session || cutoff < _cutoff) return false;
        if (cutoff > _cutoff) Clear(session, cutoff);
        if (BaselineCount < 0) BaselineCount = 0;
        return true;
    }

    internal void Enqueue(in ProjectileEvent value, ShipController? shooter, long now)
    {
        var baseline = value.Kind == ProjectileEventKind.Baseline;
        if (value.Session != _session || (baseline ? value.Tick > _cutoff : value.Tick <= _cutoff)) return;
        if (value.Kind == ProjectileEventKind.Correction)
        {
            // Updates only move existing visuals and must not consume a launch or termination identity.
            if (value.Tick < now - ShotSequenceWindow.RetentionTicks || value.Tick > now + 32) return;
        }
        else
        {
            var flight = ProjectileEventCodec.IsFlight(value.Kind);
            var window = flight ? _launches : _terminations;
            var tick = baseline ? _cutoff : value.Tick;
            if (!window.Accept(value.Session, value.Item, value.Sequence, tick, baseline ? _cutoff : now)) return;
            // A terminal received first must not let a delayed launch resurrect its dummy.
            if (!flight) _launches.Accept(value.Session, value.Item, value.Sequence, tick, now);
        }
        if (_count == _pending.Length) { Drops++; return; }
        _pending[_count++] = (value, shooter);
        if (baseline) BaselineCount++;
        HighWater = Math.Max(HighWater, _count);
    }

    internal void Present(double localTick, double remoteTick, Action<ProjectileEvent, ShipController?, double>? present)
    {
        var remaining = 0;
        for (var i = 0; i < _count; i++)
        {
            var (value, ship) = _pending[i];
            if (ship != null && (!GodotObject.IsInstanceValid(ship) ||
                (ship.ControllingPlayer?.ControlGeneration ?? 0) != value.Generation)) ship = null;
            var timeline = ship?.LocallyControlled == true ? localTick : remoteTick;
            if (value.Tick > timeline)
            {
                if (remaining != i) _pending[remaining] = _pending[i];
                remaining++;
            }
            else if (!ProjectileEventCodec.IsFlight(value.Kind) || timeline - value.Tick < value.DurationTicks)
                present?.Invoke(value, ship, timeline);
        }
        if (_count != remaining) Array.Clear(_pending, remaining, _count - remaining);
        _count = remaining;
    }
}
