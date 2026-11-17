using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

internal static class RuntimeTestConfiguration
{
    internal static InstalledShipConfiguration ForStats(ResolvedShipStats stats, ulong batteryIdentity = 0) =>
        new(stats.Speed != 0 || stats.AfterBurnerSpeed != 0 || stats.RotationSpeed != 0 ||
            stats.Acceleration != 0 || stats.AfterBurnerAcceleration != 0 || stats.EngineEnergyConsumption != 0,
            stats.Armor != 0, stats.RechargeTime != 0, stats.EnergyProduction != 0,
            stats.EnergyStorage != 0, true, batteryIdentity, 9);

    internal static void ApplyTestStats(this ShipRuntime runtime, ResolvedShipStats stats, ulong batteryIdentity) =>
        runtime.ApplyConfiguration(stats, ForStats(stats, batteryIdentity));
}
