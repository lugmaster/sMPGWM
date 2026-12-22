using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

internal class ShipGameplaySyncState
{
    public long Revision, LastHitRevision, ShieldDowntimeDeadline, AuthoritativeTick, ConfigurationRevision;
    public ShieldContact LatestShieldContact;
    public double? ShieldRecoveryRestored;
    public double Current, EnergyCurrent, HealthCurrent, ToolEnergyConsumption;
    public int FactionId;
    public TargetCategories AttackPermissions;
    public long WeaponReactivationTick;
    public bool EnergyDepleted, ShieldProtectionAvailable, AfterburnerActive;
    public HightechState Hightech;
    public InstalledShipConfiguration InstalledShipConfiguration;
    public ResolvedShipStats ResolvedShipStats;
    public readonly List<BehaviourInstance> Behaviours = new(ShipRuntime.MaxBehaviours);
    public readonly List<string> Conditions = new(ShipRuntime.MaxConditions);
    public readonly List<AbilityCooldownState> Cooldowns = new(ShipRuntime.MaxAbilityCooldowns);
}
