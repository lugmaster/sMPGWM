using System;
using sMPGWM.Scripts.CombatSystem;

namespace sMPGWM.Scripts.SpaceStationSystem;

public sealed class SpaceStationRuntime
{
    private readonly EnergySystem.EnergySystem _energy = new();
    private readonly double _energyDemand;
    public SpaceStationDefinition Definition { get; }
    public double Health { get; private set; }
    public double Shield { get; private set; }
    public double Energy => _energy.Current;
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
        _energyDemand = definition.EnergyConsumption;
        for (var i = 0; i < definition.Turrets.Count; i++)
            _energyDemand += definition.Turrets[i].EnergyConsumption;
        SetEnergy(definition.EnergyStorage);
        LastRefreshTime = simulationTime;
    }

    private void SetEnergy(double energy) => _energy.Install(energy, 0,
        EnergySystem.EnergySystem.IsDepleted(energy, Definition.EnergyProduction, _energyDemand));

    public bool TrySpendEnergy(double cost)
    {
        if (Destroyed || _energy.Depleted || !_energy.CanSpend(cost)) return false;
        _energy.Spend(cost);
        _energy.RefreshPower(Definition.EnergyProduction, _energyDemand);
        return true;
    }

    public void Refresh(double simulationTime)
    {
        ValidateTime(simulationTime);
        if (simulationTime < LastRefreshTime) throw new ArgumentOutOfRangeException(nameof(simulationTime));
        var elapsed = simulationTime - LastRefreshTime;
        LastRefreshTime = simulationTime;
        if (elapsed == 0 || Destroyed) return;
        _energy.Advance(Definition.EnergyStorage, Definition.EnergyProduction, _energyDemand, elapsed);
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

    internal void Restore(double health, double shield, double energy, double downtime, double lastRefreshTime)
    {
        ValidateTime(lastRefreshTime);
        if (!double.IsFinite(health) || health < 0 || health > Definition.Health ||
            !double.IsFinite(shield) || shield < 0 || shield > Definition.ShieldCapacity ||
            !EnergySystem.EnergySystem.IsValid(energy, Definition.EnergyStorage) ||
            !double.IsFinite(downtime) || downtime < 0 || downtime > Definition.DownTime / 1000)
            throw new ArgumentException("Invalid station resource state.");
        Health = health;
        Shield = shield;
        SetEnergy(energy);
        ShieldDowntimeRemaining = downtime;
        LastRefreshTime = lastRefreshTime;
    }

    private static void ValidateTime(double time)
    {
        if (!double.IsFinite(time) || time < 0) throw new ArgumentOutOfRangeException(nameof(time));
    }
}
