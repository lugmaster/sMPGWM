using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

internal static class ShipRuntimeFixture
{
    internal static ShipRuntime WithCombatSystems()
    {
        var runtime = new ShipRuntime(100);
        runtime.ApplyConfiguration(new ResolvedShipStats(100, 150, 1, 1, 1, 1, 0, 50, 5000, 0, 20, 5, 100)
            { HealthCapacity = 100 }, new(true, false, true, true, true, true, 1, 1));
        runtime.InitializeResources();
        return runtime;
    }

    internal static ShipRuntime WithShield(double capacity, double current)
    {
        var runtime = new ShipRuntime();
        runtime.ApplyConfiguration(new ResolvedShipStats(0, 0, 0, 0, 0, 0, 0, capacity, 5000, 0, 0, 0, 0),
            new InstalledShipConfiguration(false, false, true, false, false, false));
        runtime.SetShieldCurrent(current);
        return runtime;
    }
}
