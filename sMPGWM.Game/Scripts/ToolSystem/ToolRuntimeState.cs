using System;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.ToolSystem;

public sealed class ToolRuntimeState
{
    public long NextPulseTick { get; private set; }
    public long Sequence { get; private set; }

    public ToolRuntimeState Capture() => new() { NextPulseTick = NextPulseTick, Sequence = Sequence };

    public bool TryPulse(long tick, double intervalSeconds)
    {
        if (tick < 0 || !double.IsFinite(intervalSeconds) || intervalSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(intervalSeconds));
        if (tick < NextPulseTick) return false;
        var next = checked(tick + Math.Max(1, SimulationTiming.MillisecondsToTicks(intervalSeconds * 1000)));
        Sequence = checked(Sequence + 1);
        NextPulseTick = next;
        return true;
    }

    public void Restore(long nextPulseTick, long sequence)
    {
        if (nextPulseTick < 0 || sequence < 0 || sequence == long.MaxValue || sequence == 0 && nextPulseTick != 0)
            throw new ArgumentException("Invalid tool pulse state.");
        NextPulseTick = nextPulseTick;
        Sequence = sequence;
    }
}
