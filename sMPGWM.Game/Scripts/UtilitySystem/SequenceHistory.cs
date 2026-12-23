using System;

namespace sMPGWM.Scripts.UtilitySystem;

internal struct SequenceHistory(long sequence, long tick)
{
    private long _highest = sequence;
    private ulong _seen = 1;
    public long LastTick { get; private set; } = tick;

    public bool Remember(long sequence, long tick)
    {
        if (sequence > _highest)
        {
            var advance = sequence - _highest;
            _seen = advance >= 64 ? 1UL : (_seen << (int)advance) | 1;
            _highest = sequence;
        }
        else
        {
            var age = _highest - sequence;
            if (age >= 64) return false;
            var bit = 1UL << (int)age;
            if ((_seen & bit) != 0) return false;
            _seen |= bit;
        }
        LastTick = Math.Max(LastTick, tick);
        return true;
    }
}
