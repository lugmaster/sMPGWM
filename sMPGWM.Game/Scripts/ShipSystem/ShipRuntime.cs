using sMPGWM.Scripts.GamePlaySystem;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.CombatSystem;
using sMPGWM.Scripts.ConditionSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime : IDisposable
{
    public const int MaxBehaviours = 64;
    public const int MaxConditions = 64;
    internal const string EnemyStandby = "enemyStandby";
    public ShipEffectState ShipEffectState { get; }
    private readonly List<string> _conditions = new(MaxConditions);
    private readonly ShieldSystem.ShieldSystem _shieldSystem = new();
    private readonly EnergySystem.EnergySystem _energySystem = new();
    private readonly HealthSystem.HealthSystem _healthSystem = new();
    private readonly StatsController _stats = new();
    private bool _disposed;
    public IReadOnlyList<Vector2> WeaponFixturePoints { get; } = Array.Empty<Vector2>();
    public InstalledShipConfiguration InstalledShipConfiguration => _stats.InstalledShipConfiguration;
    public bool AbilityAdmissionAvailable => !_disposed;
    internal EnemyDefinition? Enemy { get; }
    public bool IsEnemy => Enemy != null;
    internal bool IsOnStandby => _conditions.Contains(EnemyStandby);
    public ResolvedShipStats BaseStats => _stats.BaseStats;
    private bool _initialized;
    internal bool IsInitialized => _initialized;
    private long _lastResourceTick = -1;
    public IReadOnlyList<BehaviourInstance> ActiveBehaviours => ShipEffectState.Active;
    public IReadOnlyList<string> Conditions { get; }
    public bool Mechanical { get; } = true;
    public ResourceState Shield => new(BaseStats.ShieldCapacity, ResolvedShipStats.ShieldCapacity, _shieldSystem.Current);
    public ResourceState Energy => new(BaseStats.EnergyStorage, ResolvedShipStats.EnergyStorage, _energySystem.Current);
    public ResourceState Health => new(BaseStats.HealthCapacity, ResolvedShipStats.HealthCapacity, _healthSystem.Current);
    public ResolvedShipStats ResolvedShipStats => _stats.ResolvedShipStats;
    public bool EnergyDepleted => _energySystem.Depleted;
    private bool BatteryEmpty => InstalledShipConfiguration.HasBattery && _energySystem.Current == 0;
    public bool AfterburnerActive { get; private set; }
    internal bool AllowsAfterburner => !IsEnemy && !IsCloaked;
    public double EnergyConsumption => _hightech.Demand(ResolvedShipStats, AfterburnerActive, ToolEnergyConsumption);
    internal bool IsDisrupted => _conditions.Contains("disrupted");
    public bool PoweredSystemsAvailable => IsAlive && !EnergyDepleted && !IsDisrupted;
    private bool CanReloadWeapons => WeaponSystemsEnabled && !DockingControlsLocked && PoweredSystemsAvailable &&
        !BatteryEmpty && !ShipEffectState.Disables(DisabledCapability.Weapons);
    public bool WeaponsAvailable => !IsBlocking && CanReloadWeapons;
    public bool MovementAvailable => InstalledShipConfiguration.HasEngine && PoweredSystemsAvailable && !ShipEffectState.Disables(DisabledCapability.Movement);
    internal bool ShieldsAvailable => PoweredSystemsAvailable && !BatteryEmpty && !ShipEffectState.Disables(DisabledCapability.Shields);
    public bool ShieldProtectionAvailable => !IsCloaked && ShieldSystem.ShieldSystem.ProtectionAvailable(
        InstalledShipConfiguration.HasShieldGenerator, ShieldsAvailable && !IsOnStandby,
        _shieldSystem.Current, AuthoritativeTick, ShieldDowntimeDeadline);
    public long ShieldDowntimeDeadline => _shieldSystem.DowntimeDeadline;
    public double? ShieldRecoveryRestored => _shieldSystem.RecoveryRestored;
    internal double ContinuousEnergyDemand => StationDocked ? 0 : EnergyConsumption;
    internal bool ShieldWaitingForSurplus => _shieldSystem.WaitingForSurplus(ResolvedShipStats.EnergyProduction, ContinuousEnergyDemand);
    private bool ShieldRechargeEnabled => !IsCloaked && ShieldsAvailable && InstalledShipConfiguration.HasShieldGenerator;
    private bool CanRegenerateShield => ShieldRechargeEnabled && !ShieldWaitingForSurplus && AuthoritativeTick >= ShieldDowntimeDeadline;
    public double ShieldRegenerationPerSecond => CanRegenerateShield
        ? ShieldRecoveryRestored.HasValue ? ResolvedShipStats.ShieldRecoveryPerSecond : ResolvedShipStats.ShieldRegenerationPerSecond
        : 0;
    internal double ShieldEnergyPerPoint => ShieldRecoveryRestored.HasValue ? 0 : ResolvedShipStats.EnergyPerShieldPoint;
    public double ShieldRechargeEnergyPerSecond => CanRegenerateShield && !ShieldRecoveryRestored.HasValue
        ? _shieldSystem.Recharge(ResolvedShipStats, AuthoritativeTick, SimulationTiming.DeltaSeconds).Normal * SimulationTiming.StepsPerSecond *
            ResolvedShipStats.EnergyPerShieldPoint : 0;
    public long AuthoritativeTick { get; private set; }
    public long ConfigurationRevision { get; private set; } = 1;
    public int FactionId { get; private set; }
    public bool IsAlive => !_disposed && !_conditions.Contains("dead");
    public long Revision { get; private set; } = 1;
    internal long LastHitRevision { get; private set; }
    internal event Action<Guid, long>? Attacked;
    public event Action? Changed;

    public ShipRuntime()
    {
        ShipEffectState = new(_stats, this);
        AbilityCooldowns = _abilityCooldowns.AsReadOnly();
        Conditions = _conditions.AsReadOnly();
    }

    public ShipRuntime(double healthCapacity) : this()
    {
        if (!double.IsFinite(healthCapacity) || healthCapacity <= 0)
            throw new ArgumentOutOfRangeException(nameof(healthCapacity));
        _stats.SetBaseStats(BaseStats with { HealthCapacity = healthCapacity }, default);
    }

    public ShipRuntime(ShipDefinition data) : this(data.Health)
    {
        Mechanical = data.Mechanical;
        WeaponFixturePoints = data.Presentation.WeaponFixturePoints;
        if (data.Turrets.Count > 0) Turrets = new(data.Turrets, data.Presentation.TurretPoints);
        ToolFixturePoint = data.Presentation.ToolFixturePoint;
        if (data.Enemy is not { } enemy) return;
        Enemy = enemy;
        _conditions.Add(EnemyStandby);
        // These flags describe available systems for effects, movement and replication.
        _stats.SetBaseStats(enemy.Stats, new InstalledShipConfiguration(
            HasEngine: true, HasHull: true, HasShieldGenerator: enemy.Stats.ShieldCapacity > 0,
            HasReactor: true, HasBattery: true));
        InitializeEnemyWeapon(enemy.Weapon);
    }

    internal ShipRuntimeState CaptureState()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_initialized || _committing) throw new InvalidOperationException("Capture requires initialized gameplay state between commits.");
        var behaviours = new BehaviourInstance[ActiveBehaviours.Count];
        for (var i = 0; i < behaviours.Length; i++) behaviours[i] = ActiveBehaviours[i];
        // A save carries neither held input nor an asteroid lock. Live replication keeps both flags.
        var hightech = Hightech with { Block = null, MiningActive = false };
        var toolDemand = MiningActive ? ResolveTools(_abilityEquipment, false, RepairActive).Demand : ToolEnergyConsumption;
        var conditions = new List<string>(_conditions);
        if (EnergyDepleted && MiningActive && !EnergySystem.EnergySystem.IsDepleted(_energySystem.Current,
                ResolvedShipStats.EnergyProduction, hightech.Demand(ResolvedShipStats, AfterburnerActive, toolDemand)))
            conditions.Remove("energyDepleted");
        return new(BaseStats, InstalledShipConfiguration, _shieldSystem.Current, _energySystem.Current,
            Revision, ConfigurationRevision, AuthoritativeTick, _lastResourceTick, ShieldDowntimeDeadline,
            FactionId, AfterburnerActive, _initialized,
            Array.AsReadOnly(behaviours), conditions.AsReadOnly())
            { HealthCurrent = _healthSystem.Current, ShieldRecoveryRestored = ShieldRecoveryRestored,
                EnemyWeapon = CaptureEnemyWeapon(),
                Turrets = Turrets?.Capture() ?? [],
                AttackPermissions = AttackPermissions,
                WeaponReactivationTick = WeaponReactivationTick,
                ToolEnergyConsumption = toolDemand,
                Hightech = hightech,
                CloakAbilityId = _cloakAbilityId,
                CloakOwner = _cloakOwner,
                CloakCooldownTicks = _cloakCooldownTicks,
                Cooldowns = CaptureCooldowns(),
                StatSources = Array.AsReadOnly(_stats.CaptureSources(includeEffects: false)) };
    }

    internal void RestoreState(ShipRuntimeState state, GameplayCatalogues definitions)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(definitions);
        if (_initialized || _committing) throw new InvalidOperationException("Restore requires an uninitialized authoritative runtime.");
        if (!ValidWeaponSettings(state.AttackPermissions, state.WeaponReactivationTick) ||
            IsEnemy && (state.AttackPermissions != TargetCategories.None || state.WeaponReactivationTick != 0) ||
            state.WeaponReactivationTick != 0 && (_coordinatedEquipment == null || _equipmentDefinition == null))
            throw new ArgumentException("Invalid restored weapon settings.");
        var expected = state.WeaponReactivationTick == 0 ? BaseStats : EquipmentStats(_equipmentDefinition!,
            _coordinatedEquipment!, _coordinatedEquipment!.EquipmentSnapshot.Slots, weaponsEnabled: false);
        if (!state.Initialized || state.BaseStats != expected || state.Configuration != InstalledShipConfiguration ||
            state.Revision < 1 || state.Revision == long.MaxValue || state.ConfigurationRevision < 1 || state.ConfigurationRevision == long.MaxValue ||
            state.AuthoritativeTick < 0 || state.LastResourceTick < -1 || state.LastResourceTick > state.AuthoritativeTick ||
            state.ShieldDowntimeDeadline < 0 || state.FactionId < 0 || !state.Configuration.IsValid ||
            state.AfterburnerActive && !state.Configuration.HasEngine ||
            !double.IsFinite(state.ToolEnergyConsumption) || state.ToolEnergyConsumption < 0 ||
            state.Behaviours == null || state.Behaviours.Count > MaxBehaviours || state.Conditions == null || state.Conditions.Count > MaxConditions)
            throw new ArgumentException("Invalid restored runtime or equipment mismatch.");

        ValidateCooldowns(state.Cooldowns, definitions);
        foreach (var cooldown in state.Cooldowns)
            if (!cooldown.ValidFor(definitions, state.AuthoritativeTick) || (cooldown.Owner == 0) != IsEnemy)
                throw new ArgumentException("Invalid restored cooldown source.");
        if (Enemy != null)
        {
            foreach (var cooldown in state.Cooldowns)
                if (!Enemy.TryGetAbility(cooldown.AbilityId, out _))
                    throw new ArgumentException("Unknown restored enemy ability.");
        }
        var prepared = new StatsController();
        prepared.SetWeaponEquipment(_coordinatedEquipment?.EquipmentSnapshot.Slots);
        prepared.SetBaseStats(state.BaseStats, state.Configuration);
        if (state.StatSources == null || state.StatSources.Count > StatsController.MaximumContributions)
            throw new ArgumentException("Invalid restored stat sources.");
        var statSources = new StatModifierSourceState[state.StatSources.Count];
        for (var i = 0; i < statSources.Length; i++)
        {
            var source = state.StatSources[i];
            if (source == null || source.Source.Kind == StatContributionKind.Effect)
                throw new ArgumentException("Effect modifiers must be restored through their behaviours.");
            statSources[i] = source;
        }
        prepared.RestoreSources(statSources);
        var behaviours = new BehaviourInstance[state.Behaviours.Count];
        var supportedBehaviours = new SupportedBehaviour[behaviours.Length];
        for (var i = 0; i < behaviours.Length; i++)
        {
            var instance = state.Behaviours[i];
            if (!instance.ValidFor(definitions, state.AuthoritativeTick, behaviours, i) ||
                !definitions.AbilityDefinitions.TryGetBehaviour(instance.DefinitionId, out var supported))
                throw new ArgumentException("Invalid restored behaviour instance.");
            supportedBehaviours[i] = supported;
            behaviours[i] = instance;
        }
        ShipEffectState.Rebuild(prepared, behaviours, supportedBehaviours, state.AuthoritativeTick);
        var stats = prepared.ResolvedShipStats;
        if (!HealthSystem.HealthSystem.IsValid(state.HealthCurrent, stats.HealthCapacity) ||
            !ShieldSystem.ShieldSystem.IsValid(state.ShieldCurrent, stats.ShieldCapacity, state.ShieldDowntimeDeadline, state.ShieldRecoveryRestored) ||
            !EnergySystem.EnergySystem.IsValid(state.EnergyCurrent, stats.EnergyStorage))
            throw new ArgumentException("Invalid restored resource values.");
        var conditions = new string[state.Conditions.Count];
        var conditionIds = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < conditions.Length; i++)
        {
            var id = state.Conditions[i];
            if (string.IsNullOrWhiteSpace(id) || !definitions.Conditions.TryGetById(id, out _) || !conditionIds.Add(id))
                throw new ArgumentException("Invalid restored condition: " + id);
            conditions[i] = id;
        }
        var depleted = conditionIds.Contains("energyDepleted");
        if (depleted != EnergySystem.EnergySystem.IsDepleted(state.EnergyCurrent, stats.EnergyProduction,
                state.Hightech.Demand(stats, state.AfterburnerActive, state.ToolEnergyConsumption)))
            throw new ArgumentException("Restored energy condition is inconsistent.");
        if (stats.HealthCapacity > 0 && (conditionIds.Contains("dead") != (state.HealthCurrent == 0) ||
            conditionIds.Contains("dead") && (state.AfterburnerActive || state.ToolEnergyConsumption != 0 || behaviours.Length != 0)))
            throw new ArgumentException("Restored health and death state are inconsistent.");

        RestoreHightech(state, conditionIds.Contains("dead"), definitions);
        RestoreEnemyWeapon(state.EnemyWeapon);
        if (Turrets == null && state.Turrets.Length != 0) throw new ArgumentException("Unexpected restored turrets.");
        Turrets?.Restore(state.Turrets);
        _stats.Restore(prepared);
        AttackPermissions = state.AttackPermissions;
        WeaponReactivationTick = state.WeaponReactivationTick;
        if (!WeaponSystemsEnabled)
            _stats.SetEquipmentContributions(EquipmentStatCalculator.CaptureContributions(
                _coordinatedEquipment!.EquipmentSnapshot.Slots, modifiers: _equipmentDefinition!.StatModifiers, weaponsEnabled: false));
        _statSourceRevision++;
        ShipEffectState.Confirm(behaviours, supportedBehaviours, state.AuthoritativeTick);
        ConfirmCooldowns(state.Cooldowns);
        _conditions.Clear();
        _conditions.AddRange(conditions);
        ShipEffectState.SynchronizeConditions(_conditions);
        _shieldSystem.Install(state.ShieldCurrent, state.ShieldDowntimeDeadline, state.ShieldRecoveryRestored);
        _energySystem.Install(state.EnergyCurrent, state.Configuration.BatteryIdentity, depleted);
        _healthSystem.Install(state.HealthCurrent);
        _lastResourceTick = state.LastResourceTick;
        AuthoritativeTick = state.AuthoritativeTick;
        AfterburnerActive = state.AfterburnerActive;
        ToolEnergyConsumption = state.ToolEnergyConsumption;
        FactionId = state.FactionId;
        ConfigurationRevision = state.ConfigurationRevision;
        Revision = state.Revision;
        _initialized = true;
        PublishInstalledState();
    }

    internal void ApplyConfiguration(ResolvedShipStats stats, InstalledShipConfiguration configuration, bool publish = true)
    {
        ValidateConfiguration(stats, configuration);
        if (BaseStats == stats && InstalledShipConfiguration == configuration) return;
        ValidateReloadCancellation();
        var beforeMovement = MovementAvailable;
        var previous = ResolvedShipStats;
        var previousEngine = InstalledShipConfiguration.HasEngine;
        var previousConfigurationRevision = ConfigurationRevision;
        _stats.SetBaseStats(stats, configuration);
        _energySystem.Reconcile(ResolvedShipStats.EnergyStorage, configuration.BatteryIdentity);
        if (!configuration.HasEngine) AfterburnerActive = false;
        ApplyStatConsequences(previous, beforeMovement);
        if (previousEngine != configuration.HasEngine && previousConfigurationRevision == ConfigurationRevision)
            ConfigurationRevision = checked(ConfigurationRevision + 1);
        Revision = checked(Revision + 1);
        if (publish) PublishChanges();
    }

    internal void ValidateConfiguration(ResolvedShipStats stats, InstalledShipConfiguration configuration)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (BaseStats.HealthCapacity > 0 && stats.HealthCapacity == 0)
            throw new ArgumentException("A ship must retain a positive health capacity.", nameof(stats));
        _stats.Preview(stats, configuration);
        _ = checked(Revision + 1);
        _ = checked(ConfigurationRevision + 1);
    }

    public void InitializeResources()
    {
        if (_disposed || _initialized) return;
        ValidateReloadCancellation();
        _initialized = true;
        _shieldSystem.Install(ResolvedShipStats.ShieldCapacity, ShieldDowntimeDeadline);
        if (IsAlive) _healthSystem.Install(ResolvedShipStats.HealthCapacity);
        _energySystem.Install(ResolvedShipStats.EnergyStorage, _energySystem.BatteryIdentity, false);
        var beforeMovement = MovementAvailable;
        RefreshPower();
        if (beforeMovement != MovementAvailable) ConfigurationRevision = checked(ConfigurationRevision + 1);
        Revision = checked(Revision + 1);
        PublishChanges();
    }

    public void SetAfterburner(bool active)
    {
        if (_disposed) return;
        active &= AllowsAfterburner && IsAlive && InstalledShipConfiguration.HasEngine;
        if (AfterburnerActive == active) return;
        ValidateReloadCancellation();
        var beforeMovement = MovementAvailable;
        // Keep demand while depleted so holding afterburner cannot oscillate the power state.
        AfterburnerActive = active;
        RefreshPower();
        if (beforeMovement != MovementAvailable) ConfigurationRevision = checked(ConfigurationRevision + 1);
        Revision = checked(Revision + 1);
        PublishChanges();
    }

    public bool AdvanceResources(long tick) => AdvanceResources(new SimulationStep(tick));

    public bool AdvanceResources(SimulationStep step)
    {
        var tick = step.Tick;
        if (_disposed) return false;
        if (tick < 0) throw new ArgumentOutOfRangeException(nameof(tick));
        if (tick <= _lastResourceTick || tick < AuthoritativeTick) return false;
        if (IsAlive) ValidateReloadCancellation();
        _lastResourceTick = tick;
        AuthoritativeTick = tick;
        var cooldownChanged = ExpireAbilityCooldowns(tick);
        if (!IsAlive)
        {
            if (cooldownChanged) PublishChanges();
            return cooldownChanged;
        }
        var beforeEnergy = _energySystem.Current;
        var beforeShield = _shieldSystem.Current;
        var beforeDepleted = EnergyDepleted;
        var beforeMovement = MovementAvailable;
        var previousDeadline = ShieldDowntimeDeadline;
        var previousRecovery = ShieldRecoveryRestored;
        _shieldSystem.Advance(ResolvedShipStats, _energySystem, ContinuousEnergyDemand, ShieldRechargeEnabled, tick, step.DeltaSeconds);
        RefreshPower();
        if (!IsCloaked && !ShieldsAvailable) _shieldSystem.Drain(ResolvedShipStats, EnergyDepleted || BatteryEmpty, tick);
        if (beforeMovement != MovementAvailable) ConfigurationRevision = checked(ConfigurationRevision + 1);
        var changed = cooldownChanged || beforeEnergy != _energySystem.Current || beforeShield != _shieldSystem.Current ||
            beforeDepleted != EnergyDepleted || previousDeadline != ShieldDowntimeDeadline ||
            previousRecovery != ShieldRecoveryRestored || tick == ShieldDowntimeDeadline;
        if (!changed) return false;
        Revision = checked(Revision + 1);
        PublishChanges();
        return true;
    }

    public bool TrySpendEnergy(double cost)
    {
        if (!double.IsFinite(cost) || cost < 0) throw new ArgumentOutOfRangeException(nameof(cost));
        if (DockingControlsLocked) return false;
        if (_disposed || !IsAlive || !PoweredSystemsAvailable || !_energySystem.CanSpend(cost)) return false;
        if (cost == 0) return true;
        ValidateReloadCancellation();
        var revision = checked(Revision + 1);
        var configurationRevision = checked(ConfigurationRevision + 1);
        var beforeMovement = MovementAvailable;
        _energySystem.Spend(cost);
        RefreshPower();
        if (beforeMovement != MovementAvailable) ConfigurationRevision = configurationRevision;
        Revision = revision;
        PublishChanges();
        return true;
    }

    private void RefreshPower()
    {
        if (IsCloaked && _energySystem.Current == 0) EndCloak(AuthoritativeTick);
        if (IsBlocking && (_energySystem.Current == 0 || !ShieldProtectionAvailable ||
            _blockAbility != null && AbilityEligibility.BlockedByCondition(_blockAbility, this)))
            ClearShieldBlock();
        _energySystem.RefreshPower(ResolvedShipStats.EnergyProduction, EnergyConsumption);
        var index = _conditions.IndexOf("energyDepleted");
        if (EnergyDepleted && index < 0)
        {
            _conditions.Add("energyDepleted");
            if (ShipEffectState.RemoveBlocked(_conditions))
            {
                ShipEffectState.SynchronizeConditions(_conditions);
                ClampResources();
                _energySystem.RefreshPower(ResolvedShipStats.EnergyProduction, EnergyConsumption);
            }
        }
        else if (!EnergyDepleted && index >= 0) _conditions.RemoveAt(index);
    }

    private void ChangeShield(double current)
    {
        _shieldSystem.Change(current, ResolvedShipStats, InstalledShipConfiguration.HasShieldGenerator, AuthoritativeTick);
        if (current == 0 && IsBlocking) ClearShieldBlock();
    }

    public ShipRelation RelationTo(ShipRuntime other) => ReferenceEquals(this, other)
        ? ShipRelation.Allied : RelationBetween(FactionId, other.FactionId);

    internal static ShipRelation RelationBetween(int observerFaction, int targetFaction)
    {
        if (observerFaction == 0 || targetFaction == 0) return ShipRelation.Neutral;
        return observerFaction == targetFaction ? ShipRelation.Allied : ShipRelation.Hostile;
    }

    public bool IsAllyOf(ShipRuntime other) => RelationTo(other) == ShipRelation.Allied;

    public bool SetFaction(int factionId)
    {
        if (_disposed) return false;
        if (factionId < 0) throw new ArgumentOutOfRangeException(nameof(factionId));
        if (FactionId == factionId) return false;
        var revision = checked(Revision + 1);
        FactionId = factionId;
        Revision = revision;
        PublishChanges();
        return true;
    }

    internal void SetEnemyCombat(bool active)
    {
        var standby = !active;
        if (!IsEnemy || IsOnStandby == standby || !IsAlive) return;
        var revision = checked(Revision + 1);
        if (standby) _conditions.Add(EnemyStandby);
        else _conditions.Remove(EnemyStandby);
        Revision = revision;
        PublishChanges();
    }

    public bool SetCondition(ConditionDefinition condition, bool active)
    {
        if (_disposed) return false;
        ArgumentNullException.ThrowIfNull(condition);
        if (string.IsNullOrWhiteSpace(condition.Id) || condition.Id.Length > 64)
            throw new ArgumentException("Invalid condition ID.", nameof(condition));
        if (condition.Id == "energyDepleted") throw new InvalidOperationException("Energy depletion is derived from the power supply.");
        if (condition.Id == EnemyStandby) throw new InvalidOperationException("Standby is controlled by the enemy agent.");
        if (condition.Id == "dead" && ResolvedShipStats.HealthCapacity > 0)
        {
            if (!active && !IsAlive) throw new InvalidOperationException("Dead ships cannot be revived implicitly.");
            return active && IsAlive && SetHealthCurrent(0);
        }
        var index = _conditions.IndexOf(condition.Id);
        if (active == (index >= 0)) return false;
        // Keep room for death, energy depletion and returning to standby.
        var reserved = IsEnemy && !IsOnStandby ? 3 : 2;
        if (active && _conditions.Count >= MaxConditions - reserved) throw new InvalidOperationException("Condition limit reached.");
        if (condition.Id == "dead" && active) ValidateReloadCancellation();
        var revision = checked(Revision + 1);
        var previous = ResolvedShipStats;
        var movementAvailable = MovementAvailable;
        if (active) _conditions.Add(condition.Id);
        else _conditions.RemoveAt(index);
        ShipEffectState.RemoveBlocked(_conditions);
        ShipEffectState.SynchronizeConditions(_conditions);
        ApplyStatConsequences(previous, movementAvailable);
        Revision = revision;
        PublishChanges();
        return true;
    }

    public bool SetHealthCurrent(double current)
    {
        if (_disposed) return false;
        if (!HealthSystem.HealthSystem.IsValid(current, ResolvedShipStats.HealthCapacity))
            throw new ArgumentOutOfRangeException(nameof(current));
        if (!IsAlive && ResolvedShipStats.HealthCapacity > 0 && current > 0)
            throw new InvalidOperationException("Dead ships cannot be revived implicitly.");
        var dies = ResolvedShipStats.HealthCapacity > 0 && current == 0 && IsAlive;
        if (current == _healthSystem.Current && !dies) return false;
        if (dies) ValidateReloadCancellation();
        var revision = checked(Revision + 1);
        var configurationRevision = dies ? checked(ConfigurationRevision + 1) : ConfigurationRevision;
        _healthSystem.Install(current);
        if (dies) EnterDeath(configurationRevision, AuthoritativeTick);
        Revision = revision;
        PublishChanges();
        return true;
    }

    public bool ApplyDamage(double amount) => ResolveDamage(amount).ShieldContact;

    public DamageResult ResolveDamage(double amount) => ResolveDamage(DamageRequest.Neutral(amount));

    public DamageResult ResolveDamage(DamageRequest request) => ResolveDamage(request, AuthoritativeTick);

    internal DamageResult ResolveDamage(DamageRequest request, long tick, bool publish = true, Guid attackerInstance = default)
    {
        if (!request.IsValid) throw new ArgumentOutOfRangeException(nameof(request));
        if (StationProtectionAvailable) return new(0, 0, true, false);
        var protectedByShield = ShieldProtectionAvailable;
        if (!IsAlive || ResolvedShipStats.HealthCapacity == 0 || request.Damage == 0) return new(0, 0, protectedByShield, false);
        if (_hightech.Block is { } block) request = request with { Damage = request.Damage * (1 - block.Reduction) };
        var (absorbed, remaining) = request.SplitShield(protectedByShield ? _shieldSystem.Current : 0);
        var health = _healthSystem.PreviewDamage(remaining, ResolvedShipStats.Armor, request.ArmorPenetrationPercent,
            request.HullDamageMultiplier);
        var healthDamage = _healthSystem.Current - health;
        if (health == 0)
        {
            _ = checked(Revision + 1);
            if (ShipEffectState.ProtectFromLethalDamage(ResolvedShipStats.HealthCapacity, out var protectedHealth))
            {
                health = protectedHealth;
                healthDamage = Math.Max(0, _healthSystem.Current - health);
                ShipEffectState.SynchronizeConditions(_conditions);
            }
        }
        var dies = health == 0;
        if (dies) ValidateReloadCancellation();
        var revision = checked(Revision + 1);
        var configurationRevision = dies ? checked(ConfigurationRevision + 1) : ConfigurationRevision;
        if (absorbed > 0) ChangeShield(_shieldSystem.Current - absorbed);
        _healthSystem.Install(health);
        if (dies) EnterDeath(configurationRevision, tick);
        else if (IsCloaked && remaining > 0 && tick - _hightech.CloakStartTick >= GameConfig.CloakDamageGraceTicks)
        {
            EndCloak(tick);
            RefreshPower();
        }
        Revision = revision;
        if (absorbed > 0 || healthDamage > 0)
        {
            // Only unshielded hits trigger the hull flash, even when this hit breaks the shield.
            if (!protectedByShield) LastHitRevision = revision;
            if (!dies && attackerInstance != Guid.Empty) Attacked?.Invoke(attackerInstance, tick);
        }
        if (publish) PublishChanges();
        return new(absorbed, healthDamage, protectedByShield, dies);
    }

    internal void Recycle()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsAlive) throw new InvalidOperationException("Only dead ships can be recycled.");
        LastHitRevision = 0;
        _conditions.Clear();
        if (IsEnemy) _conditions.Add(EnemyStandby);
        _abilityCooldowns.Clear();
        _enemyWeapon?.ReloadFully(resetCooldown: true);
        Turrets?.ResetCooldowns();
        _healthSystem.Install(ResolvedShipStats.HealthCapacity);
        _shieldSystem.Install(ResolvedShipStats.ShieldCapacity, 0);
        _energySystem.Install(ResolvedShipStats.EnergyStorage, _energySystem.BatteryIdentity, false);
        Revision = checked(Revision + 1);
        ConfigurationRevision = checked(ConfigurationRevision + 1);
        RefreshPower();
        PublishChanges();
    }

    internal void ResetForRespawn()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (IsAlive) throw new InvalidOperationException("Respawn requires a dead ship.");
        LastHitRevision = 0;
        Turrets?.ResetCooldowns();
        ShipEffectState.RemoveAll();
        _conditions.Clear();
        AfterburnerActive = false;
        ToolEnergyConsumption = 0;
        _healthSystem.Install(ResolvedShipStats.HealthCapacity);
        _shieldSystem.Install(ResolvedShipStats.ShieldCapacity, 0);
        _energySystem.Install(ResolvedShipStats.EnergyStorage, _energySystem.BatteryIdentity, false);
        RefreshPower();
        Revision = checked(Revision + 1);
        ConfigurationRevision = checked(ConfigurationRevision + 1);
        PublishChanges();
    }

    private void EnterDeath(long configurationRevision, long tick)
    {
        if (IsCloaked) EndCloak(tick);
        ClearShieldBlock();
        InstallHightech(default);
        _conditions.Add("dead");
        AfterburnerActive = false;
        ToolEnergyConsumption = 0;
        ShipEffectState.RemoveAll();
        ShipEffectState.SynchronizeConditions(_conditions);
        ClampResources();
        RefreshPower();
        ConfigurationRevision = configurationRevision;
    }

    public bool SetShieldCurrent(double current)
    {
        if (_disposed || IsCloaked) return false;
        if (current == _shieldSystem.Current) return false;
        var revision = checked(Revision + 1);
        ChangeShield(current);
        Revision = revision;
        PublishChanges();
        return true;
    }

    private bool _committing;
    internal void PublishChanges()
    {
        if (_committing || _disposed) return;
        CoordinateWeapons();
        Changed?.Invoke();
    }

    private void PublishInstalledState()
    {
        if (!_committing && !_disposed) Changed?.Invoke();
    }

    internal bool ApplyBehaviour(SupportedBehaviour definition, long tick, long instance, out bool created,
        BehaviourSource source = default, string? casterId = null, int faction = 0,
        TargetCategories affectedTargets = TargetCategories.None, EffectSource sourceId = EffectSource.None,
        AbilityDefinition? ability = null, int effectIndex = 0)
    {
        if (!IsAlive) { created = false; return false; }
        ValidateReloadCancellation();
        var nextRevision = checked(Revision + 1);
        var previous = ResolvedShipStats;
        var movementAvailable = MovementAvailable;
        var application = new BehaviourInstance(definition.Definition.Id, instance, 0)
        {
            Source = source, CasterId = casterId, Faction = faction, AffectedTargets = affectedTargets,
            SourceId = sourceId, Ability = ability, EffectIndex = effectIndex
        };
        if (!ShipEffectState.Apply(definition, tick, application, out created))
            return false;
        ShipEffectState.SynchronizeConditions(_conditions);
        ApplyStatConsequences(previous, movementAvailable);
        Revision = nextRevision;
        return true;
    }

    internal bool RemoveSourceBehaviour(string definitionId, BehaviourSource source)
    {
        if (_disposed || !ShipEffectState.Contains(definitionId, source)) return false;
        var revision = checked(Revision + 1);
        var previous = ResolvedShipStats;
        var movementAvailable = MovementAvailable;
        ShipEffectState.RemoveSource(definitionId, source);
        ShipEffectState.SynchronizeConditions(_conditions);
        ApplyStatConsequences(previous, movementAvailable);
        Revision = revision;
        PublishChanges();
        return true;
    }

    public bool Expire(long tick)
    {
        if (_disposed || tick < AuthoritativeTick) return false;
        ValidateReloadCancellation();
        AuthoritativeTick = tick;
        var previous = ResolvedShipStats;
        var movementAvailable = MovementAvailable;
        if (!ShipEffectState.Expire(tick)) return false;
        ShipEffectState.SynchronizeConditions(_conditions);
        ApplyStatConsequences(previous, movementAvailable);
        Revision = checked(Revision + 1);
        PublishChanges();
        return true;
    }

    internal bool Confirm(long revision, double current, IReadOnlyList<BehaviourInstance> behaviours,
        int factionId, IReadOnlyList<string> conditions, ResolvedShipStats stats, double energyCurrent,
        bool energyDepleted, bool shieldProtectionAvailable, long shieldDowntimeDeadline, long authoritativeTick,
        long configurationRevision, bool afterburnerActive, double healthCurrent,
        InstalledShipConfiguration configuration, IReadOnlyList<AbilityCooldownState>? cooldowns = null, double toolEnergyConsumption = 0,
        AbilityDefinitions? abilities = null, HightechState hightech = default, long lastHitRevision = 0,
        TargetCategories attackPermissions = TargetCategories.None, long weaponReactivationTick = 0, double? shieldRecoveryRestored = null)
    {
        if (_disposed || revision <= Revision || authoritativeTick < AuthoritativeTick || configurationRevision < ConfigurationRevision) return false;
        if (lastHitRevision < LastHitRevision || lastHitRevision > revision) throw new ArgumentException("Invalid hit revision.");
        if (!ValidWeaponSettings(attackPermissions, weaponReactivationTick)) throw new ArgumentException("Invalid weapon settings.");
        ValidateCooldowns(cooldowns ?? Array.Empty<AbilityCooldownState>());
        ValidateConfirmation(current, behaviours, factionId, conditions, stats, energyCurrent,
            energyDepleted, shieldProtectionAvailable, shieldDowntimeDeadline, authoritativeTick,
            configurationRevision, afterburnerActive, healthCurrent, configuration, toolEnergyConsumption, hightech, abilities, shieldRecoveryRestored);
        _stats.Confirm(stats, configuration);
        _shieldSystem.Install(current, shieldDowntimeDeadline, shieldRecoveryRestored);
        _energySystem.Install(energyCurrent, configuration.BatteryIdentity, energyDepleted);
        _healthSystem.Install(healthCurrent);
        AfterburnerActive = afterburnerActive;
        ToolEnergyConsumption = toolEnergyConsumption;
        InstallHightech(hightech);
        AuthoritativeTick = authoritativeTick;
        ConfigurationRevision = configurationRevision;
        LastHitRevision = lastHitRevision;
        AttackPermissions = attackPermissions;
        WeaponReactivationTick = weaponReactivationTick;
        _initialized = true;
        CopyConfirmedState(revision, behaviours, factionId, conditions, abilities);
        ConfirmCooldowns(cooldowns ?? Array.Empty<AbilityCooldownState>());
        PublishInstalledState();
        return true;
    }

    internal void ValidateSyncState(ShipGameplaySyncState state, AbilityDefinitions? abilities = null)
    {
        if (state.LastHitRevision < LastHitRevision) throw new ArgumentException("Stale hit revision.");
        ValidateSyncShape(state, abilities);
    }

    internal static void ValidateSyncShape(ShipGameplaySyncState state, AbilityDefinitions? abilities = null)
    {
        if (state.Revision < 1) throw new ArgumentException("Invalid gameplay revision.");
        if (state.LastHitRevision < 0 || state.LastHitRevision > state.Revision || !state.LatestShieldContact.IsValidFor(state.Revision))
            throw new ArgumentException("Invalid hit revision or shield contact.");
        if (!ValidWeaponSettings(state.AttackPermissions, state.WeaponReactivationTick)) throw new ArgumentException("Invalid weapon settings.");
        ValidateCooldowns(state.Cooldowns);
        ValidateConfirmation(state.Current, state.Behaviours, state.FactionId, state.Conditions, state.ResolvedShipStats,
            state.EnergyCurrent, state.EnergyDepleted, state.ShieldProtectionAvailable, state.ShieldDowntimeDeadline,
            state.AuthoritativeTick, state.ConfigurationRevision, state.AfterburnerActive, state.HealthCurrent,
            state.InstalledShipConfiguration, state.ToolEnergyConsumption, state.Hightech, abilities, state.ShieldRecoveryRestored);
    }

    private static void ValidateConfirmation(double current, IReadOnlyList<BehaviourInstance> behaviours,
        int factionId, IReadOnlyList<string> conditions, ResolvedShipStats stats, double energyCurrent,
        bool energyDepleted, bool shieldProtectionAvailable, long shieldDowntimeDeadline, long authoritativeTick,
        long configurationRevision, bool afterburnerActive, double healthCurrent, InstalledShipConfiguration configuration,
        double toolEnergyConsumption, HightechState hightech, AbilityDefinitions? abilities, double? shieldRecoveryRestored)
    {
        ArgumentNullException.ThrowIfNull(conditions);
        ArgumentNullException.ThrowIfNull(behaviours);
        if (conditions.Count > MaxConditions || behaviours.Count > MaxBehaviours)
            throw new ArgumentException("Confirmed gameplay state exceeds limits.");
        var dead = false;
        var shieldsDisabled = false;
        for (var i = 0; i < conditions.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(conditions[i]) || conditions[i].Length > 64)
                throw new ArgumentException("Invalid confirmed condition.");
            for (var j = 0; j < i; j++)
                if (conditions[i] == conditions[j]) throw new ArgumentException("Duplicate confirmed condition.");
            if (conditions[i] == "dead") dead = true;
            if (conditions[i] is "disrupted" or EnemyStandby) shieldsDisabled = true;
        }
        for (var i = 0; i < behaviours.Count; i++)
        {
            var instance = behaviours[i];
            if (abilities != null && !instance.Suppressed && abilities.TryGetBehaviour(instance.DefinitionId, out var prepared) &&
                (prepared.DisabledMask & (1 << (int)DisabledCapability.Shields)) != 0) shieldsDisabled = true;
            if (instance.RuntimeId <= 0 || !instance.HasValidLifetime || string.IsNullOrWhiteSpace(instance.DefinitionId))
                throw new ArgumentException("Invalid confirmed behaviour.");
            for (var j = 0; j < i; j++)
                if (instance.RuntimeId == behaviours[j].RuntimeId)
                    throw new ArgumentException("Duplicate confirmed behaviour.");
        }
        if (stats.HealthCapacity > 0 && (dead != (healthCurrent == 0) || dead && (afterburnerActive || toolEnergyConsumption != 0 || behaviours.Count != 0)))
            throw new ArgumentException("Confirmed health and death state are inconsistent.");
        if (!configuration.Allows(stats) || stats.ShieldFlatModifier != 0 ||
            !ShieldSystem.ShieldSystem.IsValid(current, stats.ShieldCapacity, shieldDowntimeDeadline, shieldRecoveryRestored) ||
            !HealthSystem.HealthSystem.IsValid(healthCurrent, stats.HealthCapacity) ||
            !EnergySystem.EnergySystem.IsValid(energyCurrent, stats.EnergyStorage) ||
            shieldDowntimeDeadline < 0 || authoritativeTick < 0 || configurationRevision < 1 ||
            behaviours.Count > MaxBehaviours || factionId < 0 || conditions.Count > MaxConditions ||
            afterburnerActive && !configuration.HasEngine ||
            !double.IsFinite(toolEnergyConsumption) || toolEnergyConsumption < 0 ||
            !hightech.IsValid(authoritativeTick, dead, energyCurrent, current, shieldDowntimeDeadline, toolEnergyConsumption, afterburnerActive) ||
            hightech.IsBlocking && !shieldProtectionAvailable ||
            energyDepleted != EnergySystem.EnergySystem.IsDepleted(energyCurrent, stats.EnergyProduction,
                hightech.Demand(stats, afterburnerActive, toolEnergyConsumption)) ||
            shieldProtectionAvailable != ShieldSystem.ShieldSystem.ProtectionAvailable(configuration.HasShieldGenerator,
                !dead && !energyDepleted && (!configuration.HasBattery || energyCurrent > 0) && !shieldsDisabled, current, authoritativeTick, shieldDowntimeDeadline))
            throw new ArgumentException("Invalid confirmed gameplay state.");
        var hasDepleted = false;
        for (var i = 0; i < conditions.Count; i++) if (conditions[i] == "energyDepleted") hasDepleted = true;
        if (hasDepleted != energyDepleted) throw new ArgumentException("Inconsistent energy condition.");
    }

    public bool CommitConfiguration(long tick)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (tick < AuthoritativeTick) return false;
        return Expire(tick);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hightech = default;
        _stats.Clear();
        _stats.Confirm(default, default);
        _shieldSystem.Install(0, 0);
        _energySystem.Install(ResolvedShipStats.EnergyStorage, _energySystem.BatteryIdentity, false);
        _healthSystem.Install(0);
        ShipEffectState.Clear();
        _conditions.Clear();
        _abilityCooldowns.Clear();
        Attacked = null;
        Changed = null;
    }

    private void CopyConfirmedState(long revision, IReadOnlyList<BehaviourInstance> behaviours, int factionId, IReadOnlyList<string> conditions, AbilityDefinitions? abilities)
    {
        ShipEffectState.Confirm(behaviours, completedTick: AuthoritativeTick, abilities: abilities);
        if (!ReferenceEquals(conditions, Conditions))
        {
            _conditions.Clear();
            for (var i = 0; i < conditions.Count; i++) _conditions.Add(conditions[i]);
        }
        FactionId = factionId;
        Revision = revision;
    }
}
