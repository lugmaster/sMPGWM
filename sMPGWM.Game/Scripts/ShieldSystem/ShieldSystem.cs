using System;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShieldSystem;

public sealed class ShieldSystem
{
    public double Current { get; private set; }
    public long DowntimeDeadline { get; private set; }

    internal static bool IsValid(double current, double capacity, long deadline) =>
        double.IsFinite(current) && current >= 0 && current <= capacity && deadline >= 0;

    internal static bool ProtectionAvailable(bool installed, bool permitted, double current, long tick, long deadline) =>
        installed && permitted && current > 0 && tick >= deadline;

    internal void Install(double current, long deadline)
    {
        Current = current;
        DowntimeDeadline = deadline;
    }

    internal void Reconcile(double capacity) => Current = Math.Min(Current, capacity);

    internal void Change(double current, ResolvedShipStats stats, bool installed, long tick)
    {
        if (!IsValid(current, stats.ShieldCapacity, DowntimeDeadline)) throw new ArgumentOutOfRangeException(nameof(current));
        var depleted = Current > 0 && current == 0 && installed && stats.ShieldCapacity > 0;
        var deadline = depleted ? checked(tick + SimulationTiming.MillisecondsToTicks(stats.DownTime)) : DowntimeDeadline;
        Install(current, deadline);
    }

    internal static double RechargePerStep(in ResolvedShipStats stats) =>
        stats.ShieldCapacity * Math.Min(1, 1000d * SimulationTiming.DeltaSeconds / stats.RechargeTime);

    internal void Advance(ResolvedShipStats stats, bool installed, bool powered, SimulationStep step)
    {
        if (!installed || stats.ShieldCapacity <= 0) return;
        var amount = RechargePerStep(stats);
        var current = !powered ? Math.Max(0, Current - amount) :
            step.Tick >= DowntimeDeadline ? Current + Math.Min(amount, stats.ShieldCapacity - Current) : Current;
        Change(current, stats, installed, step.Tick);
    }
}
