using System;

namespace sMPGWM.Scripts.GamePlaySystem;

public readonly record struct SimulationStep
{
    public long Tick { get; }
    public double DeltaSeconds => SimulationTiming.DeltaSeconds;

    public SimulationStep(long tick)
    {
        if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
        Tick = tick;
    }
}
