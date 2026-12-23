using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed record ShipRuntimeState(
    ResolvedShipStats BaseStats,
    InstalledShipConfiguration Configuration,
    double ShieldCurrent,
    double EnergyCurrent,
    long Revision,
    long ConfigurationRevision,
    long AuthoritativeTick,
    long LastResourceTick,
    long ShieldDowntimeDeadline,
    int FactionId,
    bool AfterburnerActive,
    bool Initialized,
    IReadOnlyList<BehaviourInstance> Behaviours,
    IReadOnlyList<string> Conditions)
{
    public double HealthCurrent { get; init; }
    internal ShipWeaponSyncState? EnemyWeapon { get; init; }
    internal MountedTurrets.State[] Turrets { get; init; } = [];
    public TargetCategories AttackPermissions { get; init; }
    public long WeaponReactivationTick { get; init; }
    public double? ShieldRecoveryRestored { get; init; }
    public double ToolEnergyConsumption { get; init; }
    public HightechState Hightech { get; init; }
    public string CloakAbilityId { get; init; } = "";
    public long CloakOwner { get; init; }
    public long CloakCooldownTicks { get; init; }
    public IReadOnlyList<AbilityCooldownState> Cooldowns { get; init; } = Array.Empty<AbilityCooldownState>();
    public IReadOnlyList<StatModifierSourceState> StatSources { get; init; } = Array.Empty<StatModifierSourceState>();

    internal bool IsDepleted(in ResolvedShipStats stats) => EnergySystem.EnergySystem.IsDepleted(
        EnergyCurrent, stats.EnergyProduction, Hightech.Demand(stats, AfterburnerActive, ToolEnergyConsumption));
}
