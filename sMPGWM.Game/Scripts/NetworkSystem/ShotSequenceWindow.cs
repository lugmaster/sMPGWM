using System;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.NetworkSystem;

public sealed class ShotSequenceWindow
{
    public const int Capacity = 512;
    public const long RetentionTicks = 120;
    private readonly ulong[] _items = new ulong[Capacity];
    private readonly SequenceHistory[] _history = new SequenceHistory[Capacity];
    private Guid _session;
    private long _cutoff = -1;
    public long CapacityDrops { get; private set; }
    public int HighWater { get; private set; }

    public void Clear(Guid session, long cutoff)
    {
        _session = session; _cutoff = cutoff;
        Array.Clear(_items);
    }

    public bool Accept(Guid session, ulong item, long sequence, long tick, long now, long? earliestTick = null)
    {
        if (session != _session || item == 0 || sequence <= 0 || tick <= _cutoff || tick < now - RetentionTicks || tick > now + 32) return false;
        // A faster clock must not recycle a sequence still admissible on the other timeline.
        var expiredBefore = (earliestTick ?? now) - RetentionTicks;
        var free = -1;
        var active = 0;
        for (var i = 0; i < Capacity; i++)
        {
            if (_items[i] != 0 && _history[i].LastTick < expiredBefore) _items[i] = 0;
            if (_items[i] == item) return _history[i].Remember(sequence, tick);
            if (_items[i] == 0) { if (free < 0) free = i; }
            else active++;
        }
        if (free < 0) { CapacityDrops++; return false; }
        _items[free] = item;
        _history[free] = new(sequence, tick);
        HighWater = Math.Max(HighWater, active + 1);
        return true;
    }
}
