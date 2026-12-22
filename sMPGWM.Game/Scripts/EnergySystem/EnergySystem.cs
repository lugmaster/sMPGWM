using System;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.EnergySystem;

public sealed class EnergySystem
{
    public double Current { get; private set; }
    public ulong BatteryIdentity { get; private set; }
    public bool Depleted { get; private set; }

    internal static bool IsValid(double current, double capacity) => double.IsFinite(current) && current >= 0 && current <= capacity;
    internal static bool IsDepleted(double current, double production, double demand) => production < demand && current == 0;

    internal void Install(double current, ulong batteryIdentity, bool depleted)
    {
        Current = current;
        BatteryIdentity = batteryIdentity;
        Depleted = depleted;
    }

    internal void Reconcile(double capacity, ulong batteryIdentity)
    {
        Current = BatteryIdentity == batteryIdentity ? Math.Min(Current, capacity) : 0;
        BatteryIdentity = batteryIdentity;
    }

    internal void RefreshPower(double production, double demand) => Depleted = IsDepleted(Current, production, demand);

    // Spend this step's production before clamping to storage so a full battery can fund recharge.
    internal double Advance(double capacity, double production, double demand, SimulationStep step, double requested = 0)
    {
        var available = Math.Max(0, Current + (production - demand) * step.DeltaSeconds);
        var paid = Math.Min(requested, available);
        Current = Math.Min(capacity, available - paid);
        return paid;
    }

    internal void Advance(double capacity, double production, double demand, double elapsed)
    {
        var delta = (production - demand) * elapsed;
        Current = delta >= 0 ? Current + Math.Min(delta, capacity - Current) : Math.Max(0, Current + delta);
        RefreshPower(production, demand);
    }

    internal bool CanSpend(double cost) => double.IsFinite(cost) && cost >= 0 && Current >= cost;

    internal void Spend(double cost)
    {
        if (!CanSpend(cost)) throw new ArgumentOutOfRangeException(nameof(cost));
        Current -= cost;
    }
}
