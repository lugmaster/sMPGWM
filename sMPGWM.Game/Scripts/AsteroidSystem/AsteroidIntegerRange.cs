using System;

namespace sMPGWM.Scripts.AsteroidSystem;

public sealed record AsteroidIntegerRange
{
    public int Min { get; }
    public int Max { get; }

    public AsteroidIntegerRange(int min, int max)
    {
        if (min < 0 || max < min)
            throw new ArgumentException($"Expected a nonnegative ordered range, got {min}..{max}.");
        Min = min;
        Max = max;
    }
}
