using System;
using sMPGWM.Scripts.GamePlaySystem;

namespace sMPGWM.Scripts.WeaponSystem;

public static class WeaponSustainedDps
{
    internal static double CalculatePair(double damage, double rate, in EffectiveWeaponValues first, in EffectiveWeaponValues second)
    {
        var left = first.MagazineCapacity;
        var right = second.MagazineCapacity;
        var leftReload = first.ReloadDurationTicks;
        var rightReload = second.ReloadDurationTicks;
        if (left == right) return Calculate(damage, rate, left, Math.Max(leftReload, rightReload));
        if (rate == 0) return 0;
        var period = SimulationTiming.StepsPerSecond / rate;
        if (leftReload <= period) return Calculate(damage, rate, right, rightReload);
        if (rightReload <= period) return Calculate(damage, rate, left, leftReload);

        // Estimate from full magazines. At every common multiple the shorter reload overlaps entirely.
        var a = left;
        var b = right;
        while (b != 0) (a, b) = (b, a % b);
        var common = (long)(left / a) * right;
        var ticksPerShot = period + (leftReload - period) / left + (rightReload - period) / right
            - (Math.Min(leftReload, rightReload) - period) / common;
        return damage * (SimulationTiming.StepsPerSecond / ticksPerShot);
    }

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
