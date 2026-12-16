using System;
using System.Collections.Generic;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.ProjectileSystem;

public sealed class ProjectilePool
{
    public const int Capacity = 512;
    private readonly ProjectileFlight[] _flights = new ProjectileFlight[Capacity];
    private long _lastTick = -1;
    public int Count { get; private set; }
    public int HighWater { get; private set; }
    public long Rejected { get; private set; }
    public ReadOnlySpan<ProjectileFlight> Active => _flights.AsSpan(0, Count);

    internal bool CanLaunch()
    {
        if (Count < Capacity) return true;
        Rejected++;
        return false;
    }

    internal void Launch(in ProjectileFlight flight)
    {
        _flights[Count++] = flight;
        HighWater = Math.Max(HighWater, Count);
    }

    internal void Advance(GameWorld world, HitscanQuery query, long tick,
        Action<ProjectileFlight, HitscanContact> complete)
    {
        if (tick <= _lastTick) return;
        var kept = 0;
        string? shooter = null;
        var faction = 0;
        for (var i = 0; i < Count; i++)
        {
            ref var flight = ref _flights[i];
            if (shooter != flight.ShooterId || faction != flight.FactionId)
            {
                shooter = flight.ShooterId;
                faction = flight.FactionId;
                query.Prepare(world, shooter, faction);
            }
            var origin = flight.PositionAt(_lastTick);
            if (flight.Target != default) flight = flight.Steer(world, origin, _lastTick, tick);
            var contact = query.Cast(origin, flight.PositionAt(tick));
            if (contact.Hit || tick - flight.LaunchTick >= flight.DurationTicks)
                complete(flight, contact);
            else
            {
                // Compact in launch order so simultaneous contacts keep a stable damage order.
                if (kept != i) _flights[kept] = flight;
                kept++;
            }
        }
        if (kept < Count) Array.Clear(_flights, kept, Count - kept);
        Count = kept;
        _lastTick = tick;
    }

    internal void Restore(IReadOnlyList<ProjectileFlight> active, long tick)
    {
        Clear();
        _lastTick = tick;
        for (var i = 0; i < active.Count; i++) Launch(active[i]);
    }

    internal void Clear()
    {
        Array.Clear(_flights, 0, Count);
        Count = HighWater = 0;
        Rejected = 0;
        _lastTick = -1;
    }
}
