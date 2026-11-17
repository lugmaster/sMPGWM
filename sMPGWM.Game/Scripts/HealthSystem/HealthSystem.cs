using System;

namespace sMPGWM.Scripts.HealthSystem;

public sealed class HealthSystem
{
    public double Current { get; private set; }

    internal static bool IsValid(double current, double capacity) => double.IsFinite(current) && current >= 0 && current <= capacity;

    internal void Install(double current) => Current = current;
    internal void Reconcile(double capacity) => Current = Math.Min(Current, capacity);

    internal double PreviewDamage(double amount, double armor) =>
        Math.Max(0, Current - amount * (100d / (100d + Math.Max(0, armor))));
}
