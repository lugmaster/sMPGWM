using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

internal static class ShipRuntimeFixture
{
    internal static ShipRuntime WithShield(double capacity, double current)
    {
        var runtime = new ShipRuntime();
        runtime.ApplyConfiguration(new ResolvedShipStats(0, 0, 0, 0, 0, 0, 0, capacity, 5000, 0, 0, 0, 0),
            new InstalledShipConfiguration(false, false, true, false, false, false));
        runtime.SetShieldCurrent(current);
        return runtime;
    }
}
