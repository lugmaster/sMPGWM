namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    internal void CaptureSyncState(ShipGameplaySyncState state)
    {
        state.Revision = Revision;
        state.LastHitRevision = LastHitRevision;
        state.Current = Shield.Current;
        state.EnergyCurrent = Energy.Current;
        state.HealthCurrent = Health.Current;
        state.ResolvedShipStats = ResolvedShipStats;
        state.InstalledShipConfiguration = InstalledShipConfiguration;
        state.FactionId = FactionId;
        state.AttackPermissions = AttackPermissions;
        state.WeaponReactivationTick = WeaponReactivationTick;
        state.ConfigurationRevision = ConfigurationRevision;
        state.AuthoritativeTick = AuthoritativeTick;
        state.ShieldDowntimeDeadline = ShieldDowntimeDeadline;
        state.ShieldRecoveryRestored = ShieldRecoveryRestored;
        state.EnergyDepleted = EnergyDepleted;
        state.ShieldProtectionAvailable = ShieldProtectionAvailable;
        state.AfterburnerActive = AfterburnerActive;
        state.ToolEnergyConsumption = ToolEnergyConsumption;
        state.Hightech = Hightech;
        state.Behaviours.Clear();
        state.Conditions.Clear();
        state.Cooldowns.Clear();
        for (var i = 0; i < ActiveBehaviours.Count; i++) state.Behaviours.Add(ActiveBehaviours[i]);
        for (var i = 0; i < Conditions.Count; i++) state.Conditions.Add(Conditions[i]);
        for (var i = 0; i < AbilityCooldowns.Count; i++) state.Cooldowns.Add(AbilityCooldowns[i]);
    }
}
