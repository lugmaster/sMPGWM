using System;
using sMPGWM.Scripts.AsteroidSystem;

namespace sMPGWM.Scripts.SensorSystem;

public static class AsteroidScanReadout
{
    public static decimal RemainingResources(AsteroidMiningSnapshot snapshot) => snapshot.Active
        ? snapshot.InitialResourceAmount * (decimal)RemainingShares(snapshot) / 55m : 0;

    public static int RecoverableResources(AsteroidMiningSnapshot snapshot, double efficiencyPercent)
    {
        if (!double.IsFinite(efficiencyPercent) || efficiencyPercent is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(efficiencyPercent));
        if (!snapshot.Active) return 0;
        // Include the accumulated fractional yield from earlier mining stages.
        var numerator = snapshot.YieldRemainder + snapshot.InitialResourceAmount *
            (decimal)RemainingShares(snapshot) * (decimal)efficiencyPercent;
        return (int)decimal.Floor(numerator / 5500m);
    }

    private static int RemainingShares(AsteroidMiningSnapshot snapshot) =>
        55 - snapshot.ProcessedThreshold * (snapshot.ProcessedThreshold + 1) / 2;
}
