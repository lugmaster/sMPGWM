using System;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    public bool ValidResources(ShipResourceUpdate update)
    {
        var dead = !IsAlive;
        return update.Revision > 0 && update.ConfigurationRevision > 0 && update.Tick >= 0 && update.ShieldDeadline >= 0 &&
            double.IsFinite(update.Shield) && update.Shield >= 0 && update.Shield <= Stats.ShieldCapacity &&
            double.IsFinite(update.Energy) && update.Energy >= 0 && update.Energy <= Stats.EnergyStorage &&
            double.IsFinite(update.Health) && update.Health >= 0 && update.Health <= Stats.HealthCapacity &&
            (Stats.HealthCapacity == 0 || dead == (update.Health == 0)) &&
            (!update.Afterburner || !dead && Stats.HasEngine && Components.Has(ShipComponentKind.Movement)) &&
            update.Depleted == (Stats.EnergyProduction < Stats.GetEnergyConsumption(update.Afterburner) && update.Energy == 0) &&
            _conditions.Contains("energyDepleted") == update.Depleted &&
            update.Protected == (!dead && Components.Has(ShipComponentKind.Power | ShipComponentKind.Shield) &&
                Stats.HasShieldGenerator && update.Shield > 0 && !update.Depleted && update.Tick >= update.ShieldDeadline);
    }

    public bool ConfirmResources(ShipResourceUpdate update)
    {
        if (_disposed || update.Revision <= Revision || update.Tick < AuthoritativeTick ||
            update.ConfigurationRevision < ConfigurationRevision) return false;
        if (!ValidResources(update)) throw new ArgumentException("Invalid resource update.");
        _shield = update.Shield;
        _energy = update.Energy;
        _health = update.Health;
        ConfigurationRevision = update.ConfigurationRevision;
        AuthoritativeTick = update.Tick;
        ShieldDowntimeDeadline = update.ShieldDeadline;
        EnergyDepleted = update.Depleted;
        AfterburnerActive = update.Afterburner;
        Revision = update.Revision;
        PublishChanges();
        return true;
    }
}
