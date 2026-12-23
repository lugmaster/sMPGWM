using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    private HightechState _hightech;
    private string _cloakAbilityId = "";
    private long _cloakCooldownTicks;
    private long _cloakOwner;
    private ItemSystem.ItemEntity? _cloakItem;
    private ItemSystem.ItemEntity? _blockGenerator;
    private AbilityDefinition? _blockAbility;

    public HightechState Hightech => _hightech with { MiningActive = MiningActive, RepairActive = RepairActive };
    public bool IsCloaked => _hightech.IsCloaked;
    public bool IsBlocking => _hightech.IsBlocking;
    internal float BlockAccelerationFactor => _hightech.Block?.AccelerationFactor ?? 1f;
    internal float BlockRotationFactor => _hightech.Block?.RotationFactor ?? 1f;
    public bool IsVisibleTo(ShipRuntime? observer) => !IsCloaked || observer != null && IsAllyOf(observer);

    internal void StartCloak(string abilityId, long tick, double extraDemand, long cooldownTicks, long owner, ItemSystem.ItemEntity? item)
    {
        if (IsCloaked || tick < AuthoritativeTick || !double.IsFinite(extraDemand) || extraDemand <= 0 ||
            cooldownTicks < 0 || cooldownTicks > long.MaxValue - tick)
            throw new InvalidOperationException("Invalid cloak activation.");
        if (cooldownTicks > 0) ValidateAbilityCooldown(abilityId, tick + cooldownTicks, owner);
        _cloakOwner = owner;
        _cloakItem = item;
        AuthoritativeTick = tick;
        SetTools(false, false, 0, publish: false);
        AfterburnerActive = false;
        _shieldSystem.Install(0, 0);
        _hightech = _hightech with { CloakStartTick = tick, CloakEnergyConsumption = extraDemand };
        _cloakAbilityId = abilityId;
        _cloakCooldownTicks = cooldownTicks;
        RefreshPower();
        Revision = checked(Revision + 1);
        PublishChanges();
    }

    internal void Decloak(long tick)
    {
        if (!IsCloaked) return;
        EndCloak(tick);
        RefreshPower();
        PublishChanges();
    }

    private void EndCloak(long tick)
    {
        var deadline = checked(tick + _cloakCooldownTicks);
        if (_cloakCooldownTicks > 0) StartAbilityCooldown(_cloakAbilityId, deadline, _cloakOwner);
        else Revision++;
        if (_cloakItem != null && _cloakItem.TryGetAbility(_cloakAbilityId, out _, out var index))
            _cloakItem.CooldownDeadlineTicks[index] = _cloakCooldownTicks == 0 ? 0 : deadline;
        _cloakItem = null;
        _cloakOwner = 0;
        _hightech = _hightech with { CloakStartTick = 0, CloakEnergyConsumption = 0 };
        _cloakAbilityId = "";
        _cloakCooldownTicks = 0;
    }

    internal void StartShieldBlock(long tick, ShieldBlockEffect block, AbilityDefinition ability, ItemSystem.ItemEntity? generator)
    {
        if (tick < AuthoritativeTick || IsBlocking || !ShieldProtectionAvailable || _energySystem.Current <= 0 || !block.IsValid)
            throw new InvalidOperationException("Invalid shield block activation.");
        _blockAbility = ability;
        _blockGenerator = generator;
        _hightech = _hightech with { Block = block };
        AuthoritativeTick = tick;
        Revision = checked(Revision + 1);
        PublishChanges();
    }

    internal void StopShieldBlock()
    {
        if (_disposed || !IsBlocking) return;
        ClearShieldBlock();
        Revision = checked(Revision + 1);
        PublishChanges();
    }

    private void ClearShieldBlock()
    {
        _blockAbility = null;
        _blockGenerator = null;
        _hightech = _hightech with { Block = null };
    }

    private void InstallHightech(HightechState hightech)
    {
        _hightech = hightech;
        ApplyReplicaTools(hightech.MiningActive, hightech.RepairActive);
    }

    private void RestoreHightech(ShipRuntimeState state, bool dead, GameplayCatalogues definitions)
    {
        var hightech = state.Hightech;
        if (!hightech.IsValid(state.AuthoritativeTick, dead, state.EnergyCurrent, state.ShieldCurrent,
                state.ShieldDowntimeDeadline, state.ToolEnergyConsumption, state.AfterburnerActive) ||
            state.CloakCooldownTicks < 0 || state.CloakCooldownTicks > long.MaxValue - state.AuthoritativeTick ||
            hightech.IsCloaked != (state.CloakOwner > 0) || !hightech.IsCloaked && state.CloakCooldownTicks != 0 ||
            !hightech.IsCloaked && state.CloakAbilityId != "" ||
            hightech.IsBlocking || hightech.MiningActive || IsEnemy && hightech != default)
            throw new ArgumentException("Invalid restored high-tech state.");
        if (hightech.IsCloaked)
        {
            if (string.IsNullOrEmpty(state.CloakAbilityId) ||
                !definitions.AbilityDefinitions.TryGetPlan(state.CloakAbilityId, out var plan) || plan.Effect is not CloakEffect)
                throw new ArgumentException("Invalid restored cloak ability.");
            if (state.Cooldowns.Count >= MaxAbilityCooldowns)
                throw new ArgumentException("Missing cooldown capacity for cloak.");
            foreach (var cooldown in state.Cooldowns)
                if (cooldown.AbilityId == state.CloakAbilityId && cooldown.Owner == state.CloakOwner) throw new ArgumentException("Cloak cannot be on cooldown while active.");
        }
        _cloakOwner = state.CloakOwner;
        if (hightech.IsCloaked && _coordinatedEquipment != null)
            _cloakItem = FindProvider(_coordinatedEquipment.EquipmentSnapshot.Slots, state.CloakAbilityId, _cloakOwner, out _)
                ?? throw new ArgumentException("Missing cloak source.");
        _cloakAbilityId = state.CloakAbilityId;
        _cloakCooldownTicks = state.CloakCooldownTicks;
        InstallHightech(hightech);
    }
}
