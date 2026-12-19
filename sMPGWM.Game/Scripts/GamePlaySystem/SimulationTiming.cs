using System;

namespace sMPGWM.Scripts.GamePlaySystem;

public static class SimulationTiming
{
    public const int StepsPerSecond = 60;
    internal const int StepsPerNetworkTick = 2;
    public const double DeltaSeconds = 1.0 / StepsPerSecond;

    public static long MillisecondsToTicks(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(milliseconds));
        return checked((long)Math.Ceiling(milliseconds * StepsPerSecond / 1000d));
    }
}
