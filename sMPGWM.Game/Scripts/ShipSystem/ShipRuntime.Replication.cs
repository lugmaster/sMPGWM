using System;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    internal bool ValidResources(ShipResourceUpdate update)
    {
        var dead = !IsAlive;
        return update.Revision > 0 && update.ConfigurationRevision > 0 && update.Tick >= 0 && update.ShieldDeadline >= 0 &&
            update.LastHitRevision >= LastHitRevision && update.LastHitRevision <= update.Revision &&
            update.LatestShieldContact.IsValidFor(update.Revision) &&
            ValidWeaponSettings(update.AttackPermissions, update.WeaponReactivationTick) &&
            ShieldSystem.ShieldSystem.IsValid(update.Shield, ResolvedShipStats.ShieldCapacity, update.ShieldDeadline, update.ShieldRecoveryRestored) &&
            EnergySystem.EnergySystem.IsValid(update.Energy, ResolvedShipStats.EnergyStorage) &&
            HealthSystem.HealthSystem.IsValid(update.Health, ResolvedShipStats.HealthCapacity) &&
            (ResolvedShipStats.HealthCapacity == 0 || dead == (update.Health == 0)) &&
            (!update.Afterburner || !dead && InstalledShipConfiguration.HasEngine) &&
            double.IsFinite(update.ToolEnergyConsumption) && update.ToolEnergyConsumption >= 0 && (!dead || update.ToolEnergyConsumption == 0) &&
            update.Hightech.IsValid(update.Tick, dead, update.Energy, update.Shield, update.ShieldDeadline, update.ToolEnergyConsumption, update.Afterburner) &&
            (!update.Hightech.IsBlocking || update.Protected) &&
            update.Depleted == EnergySystem.EnergySystem.IsDepleted(update.Energy, ResolvedShipStats.EnergyProduction,
                update.Hightech.Demand(ResolvedShipStats, update.Afterburner, update.ToolEnergyConsumption)) &&
            _conditions.Contains("energyDepleted") == update.Depleted &&
            update.Protected == ShieldSystem.ShieldSystem.ProtectionAvailable(InstalledShipConfiguration.HasShieldGenerator,
                PoweredSystemsAvailable && (!InstalledShipConfiguration.HasBattery || update.Energy > 0) &&
                !ShipEffectState.Disables(AbilitySystem.DisabledCapability.Shields) && !IsOnStandby, update.Shield, update.Tick, update.ShieldDeadline);
    }

    internal bool ConfirmResources(ShipResourceUpdate update)
    {
        if (_disposed || update.Revision <= Revision || update.Tick < AuthoritativeTick ||
            update.ConfigurationRevision < ConfigurationRevision) return false;
        if (!ValidResources(update)) throw new ArgumentException("Invalid resource update.");
        _shieldSystem.Install(update.Shield, update.ShieldDeadline, update.ShieldRecoveryRestored);
        _energySystem.Install(update.Energy, _energySystem.BatteryIdentity, update.Depleted);
        _healthSystem.Install(update.Health);
        ConfigurationRevision = update.ConfigurationRevision;
        AuthoritativeTick = update.Tick;
        AfterburnerActive = update.Afterburner;
        ToolEnergyConsumption = update.ToolEnergyConsumption;
        InstallHightech(update.Hightech);
        Revision = update.Revision;
        LastHitRevision = update.LastHitRevision;
        AttackPermissions = update.AttackPermissions;
        WeaponReactivationTick = update.WeaponReactivationTick;
        PublishInstalledState();
        return true;
    }
}
