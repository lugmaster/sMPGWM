using System;
using sMPGWM.Scripts.CombatSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed class SpaceStationRuntime
{
    public SpaceStationDefinition Definition { get; }
    public double Health { get; private set; }
    public double Shield { get; private set; }
    public double ShieldDowntimeRemaining { get; private set; }
    public double LastRefreshTime { get; private set; }
    public bool Destroyed => Health <= 0;
    public event Action<double>? Refreshed;

    public SpaceStationRuntime(SpaceStationDefinition definition, double simulationTime)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ValidateTime(simulationTime);
        Definition = definition;
        Health = definition.Health;
        Shield = definition.ShieldCapacity;
        LastRefreshTime = simulationTime;
    }

    public void Refresh(double simulationTime)
    {
        ValidateTime(simulationTime);
        if (simulationTime < LastRefreshTime) throw new ArgumentOutOfRangeException(nameof(simulationTime));
        var elapsed = simulationTime - LastRefreshTime;
        LastRefreshTime = simulationTime;
        if (elapsed == 0 || Destroyed) return;
        Health += Math.Min(Definition.Health - Health, Definition.HealthRegeneration * elapsed);
        var rechargeSeconds = Math.Max(0, elapsed - ShieldDowntimeRemaining);
        ShieldDowntimeRemaining = Math.Max(0, ShieldDowntimeRemaining - elapsed);
        if (Definition.ShieldCapacity > 0)
            Shield += Math.Min(Definition.ShieldCapacity - Shield,
                Definition.ShieldCapacity * Math.Min(1, rechargeSeconds * 1000 / Definition.RechargeTime));
        Refreshed?.Invoke(elapsed);
    }

    public DamageResult Damage(double amount, double simulationTime) =>
        Damage(DamageRequest.Neutral(amount), simulationTime);

    public DamageResult Damage(DamageRequest request, double simulationTime)
    {
        if (!request.IsValid) throw new ArgumentOutOfRangeException(nameof(request));
        Refresh(simulationTime);
        if (Destroyed || request.Damage == 0) return default;
        var healthBefore = Health;
        var (absorbed, remaining) = request.SplitShield(ShieldDowntimeRemaining > 0 ? 0 : Shield);
        Shield -= absorbed;
        if (absorbed > 0 && Shield == 0) ShieldDowntimeRemaining = Definition.DownTime / 1000;
        Health = Math.Max(0, Health - remaining * request.HullDamageMultiplier);
        return new DamageResult(absorbed, healthBefore - Health, absorbed > 0, Destroyed);
    }

    internal void Restore(double health, double shield, double downtime, double lastRefreshTime)
    {
        ValidateTime(lastRefreshTime);
        if (!double.IsFinite(health) || health < 0 || health > Definition.Health ||
            !double.IsFinite(shield) || shield < 0 || shield > Definition.ShieldCapacity ||
            !double.IsFinite(downtime) || downtime < 0 || downtime > Definition.DownTime / 1000)
            throw new ArgumentException("Invalid station resource state.");
        Health = health;
        Shield = shield;
        ShieldDowntimeRemaining = downtime;
        LastRefreshTime = lastRefreshTime;
    }

    private static void ValidateTime(double time)
    {
        if (!double.IsFinite(time) || time < 0) throw new ArgumentOutOfRangeException(nameof(time));
    }
}
