using System;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.EnergySystem;
public sealed class PowerSystem
{
    internal double Advance(double energy, ResolvedShipStats stats, double consumption)
    {
        var delta = (stats.EnergyProduction - consumption) / ShipRuntime.PhysicsStepsPerSecond;
        return delta >= 0 ? energy + Math.Min(delta, stats.EnergyStorage - energy) : Math.Max(0, energy + delta);
    }
}
