using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed class GameplaySnapshotBuffer : ShipGameplaySyncState
{
    public string Entity = "";

    public GameplaySnapshotEntry ToEntry() => new(Entity, Revision, Current, Behaviours.ToArray(),
        FactionId, Conditions.ToArray(), ResolvedShipStats, EnergyCurrent, EnergyDepleted, ShieldProtectionAvailable,
        ShieldDowntimeDeadline, AuthoritativeTick, ConfigurationRevision)
    {
        ShieldRecoveryRestored = ShieldRecoveryRestored,
        LastHitRevision = LastHitRevision, LatestShieldContact = LatestShieldContact,
        AfterburnerActive = AfterburnerActive, InstalledShipConfiguration = InstalledShipConfiguration,
        WeaponReactivationTick = WeaponReactivationTick, AttackPermissions = AttackPermissions,
        HealthCurrent = HealthCurrent, Cooldowns = Cooldowns.ToArray(), ToolEnergyConsumption = ToolEnergyConsumption, Hightech = Hightech
    };
}
