using System;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShieldSystem;
public sealed class ShieldSystem
{
    internal double Advance(double shield, ResolvedShipStats stats, bool powered, long tick, long deadline)
    {
        if (!stats.HasShieldGenerator || stats.ShieldCapacity <= 0) return shield;
        var amount = stats.ShieldCapacity * Math.Min(1, 1000d / ShipRuntime.PhysicsStepsPerSecond / stats.RechargeTime);
        if (!powered) return Math.Max(0, shield - amount);
        return tick >= deadline ? shield + Math.Min(amount, stats.ShieldCapacity - shield) : shield;
    }
}
