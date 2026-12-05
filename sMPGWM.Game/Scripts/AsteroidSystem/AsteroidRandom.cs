using System;
namespace sMPGWM.Scripts.AsteroidSystem;
internal sealed class AsteroidRandom(ulong seed)
{
    private ulong _state = seed;
    internal ulong Next() => AsteroidSeed.Mix(unchecked(_state += 0x9E3779B97F4A7C15UL));
    internal double Unit() => (Next() >> 11) * (1.0 / 9007199254740992.0);
    internal int Integer(int maximum)
    {
        if (maximum <= 0) throw new ArgumentOutOfRangeException(nameof(maximum));
        var bound = (ulong)maximum;
        var threshold = unchecked(0UL - bound) % bound;
        ulong value;
        do value = Next(); while (value < threshold);
        return (int)(value % bound);
    }
    internal int Range(AsteroidIntegerRange range) => range.Min + Integer(range.Max - range.Min + 1);
}
