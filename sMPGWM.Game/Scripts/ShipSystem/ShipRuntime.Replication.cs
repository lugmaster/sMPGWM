using System;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    internal bool ValidResources(ShipResourceUpdate update)
    {
        var dead = !IsAlive;
        return update.Revision > 0 && update.ConfigurationRevision > 0 && update.Tick >= 0 && update.ShieldDeadline >= 0 &&
            ShieldSystem.ShieldSystem.IsValid(update.Shield, Stats.ShieldCapacity, update.ShieldDeadline) &&
            EnergySystem.EnergySystem.IsValid(update.Energy, Stats.EnergyStorage) &&
            HealthSystem.HealthSystem.IsValid(update.Health, Stats.HealthCapacity) &&
            (Stats.HealthCapacity == 0 || dead == (update.Health == 0)) &&
            (!update.Afterburner || !dead && Configuration.HasEngine) &&
            update.Depleted == EnergySystem.EnergySystem.IsDepleted(update.Energy, Stats.EnergyProduction, Stats.GetEnergyConsumption(update.Afterburner)) &&
            _conditions.Contains("energyDepleted") == update.Depleted &&
            update.Protected == ShieldSystem.ShieldSystem.ProtectionAvailable(Configuration.HasShieldGenerator, !dead && !update.Depleted && !_conditions.Contains("disrupted"), update.Shield, update.Tick, update.ShieldDeadline);
    }

    internal bool ConfirmResources(ShipResourceUpdate update)
    {
        if (_disposed || update.Revision <= Revision || update.Tick < AuthoritativeTick ||
            update.ConfigurationRevision < ConfigurationRevision) return false;
        if (!ValidResources(update)) throw new ArgumentException("Invalid resource update.");
        _shieldSystem.Install(update.Shield, update.ShieldDeadline);
        _energySystem.Install(update.Energy, _energySystem.BatteryIdentity, update.Depleted);
        _healthSystem.Install(update.Health);
        ConfigurationRevision = update.ConfigurationRevision;
        AuthoritativeTick = update.Tick;
        AfterburnerActive = update.Afterburner;
        Revision = update.Revision;
        PublishInstalledState();
        return true;
    }
}
