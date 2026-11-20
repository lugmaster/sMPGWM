using System;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.WeaponSystem;

public static class WeaponSustainedDps
{
    public static double Calculate(double damage, double attacksPerSecond, int magazineCapacity, long reloadTicks)
    {
        if (!double.IsFinite(damage) || damage < 0 || !double.IsFinite(attacksPerSecond) ||
            attacksPerSecond < 0 || attacksPerSecond > SimulationTiming.StepsPerSecond || magazineCapacity < 0 ||
            reloadTicks < 0 || magazineCapacity > 0 && reloadTicks == 0)
            throw new ArgumentOutOfRangeException(nameof(damage));
        if (attacksPerSecond == 0 || damage == 0) return 0;
        var shotsPerSecond = attacksPerSecond;
        if (magazineCapacity > 0)
        {
            var period = SimulationTiming.StepsPerSecond / attacksPerSecond;
            // Short reloads finish before cadence is due and preserve its fractional phase.
            // Longer reloads restart phase at each new magazine in WeaponRuntimeState.
            if (reloadTicks > Math.Floor(period))
            {
                var lastShotTick = Math.Ceiling((magazineCapacity - 1d) * period - 1e-9);
                shotsPerSecond = magazineCapacity * (double)SimulationTiming.StepsPerSecond / (lastShotTick + reloadTicks);
            }
        }
        var result = damage * shotsPerSecond;
        if (!double.IsFinite(result)) throw new InvalidOperationException("Sustained weapon damage overflows.");
        return result;
    }
}
