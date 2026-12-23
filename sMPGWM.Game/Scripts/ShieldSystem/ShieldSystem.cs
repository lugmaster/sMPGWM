using System;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShieldSystem;

public sealed class ShieldSystem
{
    public double Current { get; private set; }
    public long DowntimeDeadline { get; private set; }

    // Null outside recovery. Damage never subtracts from the cumulative amount restored.
    public double? RecoveryRestored { get; private set; }

    internal static bool IsValid(double current, double capacity, long deadline, double? recoveryRestored = null) =>
        double.IsFinite(current) && current >= 0 && current <= capacity && deadline >= 0 &&
        (recoveryRestored == null || recoveryRestored >= current && recoveryRestored < capacity);

    internal static bool ProtectionAvailable(bool installed, bool permitted, double current, long tick, long deadline) =>
        installed && permitted && current > 0 && tick >= deadline;

    internal void Install(double current, long deadline, double? recoveryRestored = null)
    {
        Current = current;
        DowntimeDeadline = deadline;
        RecoveryRestored = recoveryRestored;
    }

    internal void Reconcile(double capacity)
    {
        Current = Math.Min(Current, capacity);
        if (RecoveryRestored >= capacity) RecoveryRestored = null;
    }

    internal void Change(double current, in ResolvedShipStats stats, bool installed, long tick)
    {
        if (!IsValid(current, stats.ShieldCapacity, DowntimeDeadline)) throw new ArgumentOutOfRangeException(nameof(current));
        var depleted = Current > 0 && current == 0 && installed && stats.ShieldCapacity > 0;
        var deadline = depleted ? checked(tick + SimulationTiming.MillisecondsToTicks(stats.DownTime)) : DowntimeDeadline;
        if (depleted) RecoveryRestored = 0;
        else if (RecoveryRestored is { } restored && current > Current)
        {
            restored += current - Current;
            RecoveryRestored = restored >= stats.ShieldCapacity - 1e-12 * stats.ShieldCapacity ? null : restored;
        }
        Current = current;
        DowntimeDeadline = deadline;
    }

    internal bool WaitingForSurplus(double production, double demand) =>
        Current == 0 && DowntimeDeadline > 0 && production <= demand;

    internal void Advance(in ResolvedShipStats stats, EnergySystem.EnergySystem energy, double demand,
        bool enabled, long tick, double elapsed)
    {
        var waiting = WaitingForSurplus(stats.EnergyProduction, demand);
        if (waiting && tick >= DowntimeDeadline) RecoveryRestored = null;
        var (recovery, normal) = enabled && !waiting ? Recharge(stats, tick, elapsed) : default;
        var cost = normal * stats.EnergyPerShieldPoint;
        var paid = energy.Advance(stats.EnergyStorage, stats.EnergyProduction, demand, elapsed, cost);
        var charge = recovery + (paid < cost ? paid / stats.EnergyPerShieldPoint : normal);
        if (charge > 0) Change(Math.Min(stats.ShieldCapacity, Current + charge), stats, true, tick);
    }

    internal (double Recovery, double Normal) Recharge(in ResolvedShipStats stats, long tick, double elapsed)
    {
        if (tick < DowntimeDeadline || Current >= stats.ShieldCapacity) return default;
        var missing = stats.ShieldCapacity - Current;
        if (RecoveryRestored is not { } restored) return (0, Math.Min(stats.ShieldRegenerationPerSecond * elapsed, missing));
        // A step can finish free recovery and spend its remaining time on normal regeneration.
        var remaining = stats.ShieldCapacity - restored;
        var recovery = stats.ShieldRecoveryPerSecond * elapsed;
        if (recovery <= remaining) return (recovery, 0);
        var normalTime = Math.Max(0, elapsed - remaining / stats.ShieldRecoveryPerSecond);
        return (remaining, Math.Min(stats.ShieldRegenerationPerSecond * normalTime, missing - remaining));
    }

    internal void Drain(in ResolvedShipStats stats, bool unpowered, long tick)
    {
        if (Current == 0) return;
        var rate = unpowered ? stats.ShieldCapacity * (GameConfig.UnpoweredShieldDrainPercentPerSecond / 100)
            : stats.ShieldRegenerationPerSecond;
        var remaining = Current - rate * SimulationTiming.DeltaSeconds;
        Change(remaining > 1e-12 * stats.ShieldCapacity ? remaining : 0, stats, true, tick);
    }
}
