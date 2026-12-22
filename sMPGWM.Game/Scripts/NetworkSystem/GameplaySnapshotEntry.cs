using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal sealed record GameplaySnapshotEntry(
    string Entity,
    long Revision,
    double Current,
    BehaviourInstance[] Behaviours,
    int FactionId,
    string[] Conditions,
    ResolvedShipStats Stats,
    double EnergyCurrent,
    bool EnergyDepleted,
    bool ShieldProtectionAvailable,
    long ShieldDowntimeDeadline,
    long AuthoritativeTick,
    long ConfigurationRevision)
{
    public long LastHitRevision { get; init; }
    public ShieldContact LatestShieldContact { get; init; }
    public long WeaponReactivationTick { get; init; }
    public TargetCategories AttackPermissions { get; init; }
    public InstalledShipConfiguration InstalledShipConfiguration { get; init; }
    public bool AfterburnerActive { get; init; }
    public HightechState Hightech { get; init; }
    public double? ShieldRecoveryRestored { get; init; }
    public double ToolEnergyConsumption { get; init; }
    public double HealthCurrent { get; init; }
    public AbilityCooldownState[] Cooldowns { get; init; } = System.Array.Empty<AbilityCooldownState>();
}
