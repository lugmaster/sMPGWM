using System;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.VfxSystem;

/// <summary>Fixed identity table. An entry is only recycled after its entire admissible event window expires.</summary>
public sealed class ShotSequenceWindow
{
    public const int Capacity = 512;
    public const int RetentionTicks = 180;
    private readonly ulong[] _items = new ulong[Capacity];
    private readonly SequenceHistory[] _history = new SequenceHistory[Capacity];
    public long CapacityDrops { get; private set; }

    public bool Remember(ulong item, long sequence, long tick, double now)
    {
        if (item == 0 || sequence <= 0) return false;
        var replacement = -1;
        for (var i = 0; i < Capacity; i++)
        {
            if (_items[i] == item) return _history[i].Remember(sequence, tick);
            if (replacement < 0 && (_items[i] == 0 || _history[i].LastTick < now - RetentionTicks)) replacement = i;
        }
        if (replacement < 0) { CapacityDrops++; return false; }
        _items[replacement] = item;
        _history[replacement] = new(sequence, tick);
        return true;
    }

    public void Clear()
    {
        Array.Clear(_items);
        CapacityDrops = 0;
    }
}
