using System;
using System.Collections.Generic;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    private HightechState _hightech;
    private string _cloakAbilityId = "";
    private long _cloakCooldownTicks;
    private long _cloakOwner;
    private ItemSystem.ItemEntity? _cloakItem;
    private CloakDamageSample[] _cloakDamage = Array.Empty<CloakDamageSample>();
    private int _firstHit, _hitCount;
    private double _damageTaken;

    public HightechState Hightech => _hightech with { MiningActive = MiningActive, RepairActive = RepairActive };
    public bool IsCloaked => _hightech.IsCloaked;
    public bool IsBlocking => _hightech.BlockDeadline > AuthoritativeTick;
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
        ShutDownTools();
        _shieldSystem.Install(0, 0);
        _hightech = _hightech with { CloakStartTick = tick, CloakEnergyConsumption = extraDemand };
        _cloakAbilityId = abilityId;
        _cloakCooldownTicks = cooldownTicks;
        ResetDamageWindow();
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
        _firstHit = _hitCount = 0;
        _damageTaken = 0;
    }

    internal void StartShieldBlock(long tick, long durationTicks, double reduction)
    {
        if (tick < AuthoritativeTick || durationTicks <= 0 || !(reduction is > 0 and <= 1))
            throw new InvalidOperationException("Invalid shield block activation.");
        _hightech = _hightech with { BlockDeadline = checked(tick + durationTicks), BlockReduction = reduction };
        AuthoritativeTick = tick;
        Revision = checked(Revision + 1);
        PublishChanges();
    }

    private bool ExpireShieldBlock(long tick)
    {
        if (_hightech.BlockDeadline == 0 || tick < _hightech.BlockDeadline) return false;
        _hightech = _hightech with { BlockDeadline = 0, BlockReduction = 0 };
        return true;
    }

    private void InstallHightech(HightechState hightech)
    {
        _hightech = hightech;
        ApplyReplicaTools(hightech.MiningActive, hightech.RepairActive);
    }

    private void ResetDamageWindow()
    {
        if (_cloakDamage.Length != GameConfig.CloakDamageWindowTicks)
            _cloakDamage = new CloakDamageSample[GameConfig.CloakDamageWindowTicks];
        _firstHit = _hitCount = 0;
        _damageTaken = 0;
    }

    private void DiscardExpiredDamage(long tick)
    {
        while (_hitCount > 0 && _cloakDamage[_firstHit].Tick <= tick - _cloakDamage.Length)
        {
            _damageTaken -= _cloakDamage[_firstHit].Damage;
            _firstHit = (_firstHit + 1) % _cloakDamage.Length;
            _hitCount--;
        }
        if (_hitCount == 0) _damageTaken = 0;
    }

    private void RecordCloakDamage(double damage)
    {
        DiscardExpiredDamage(AuthoritativeTick);
        var index = (_firstHit + _hitCount) % _cloakDamage.Length;
        var last = (index + _cloakDamage.Length - 1) % _cloakDamage.Length;
        if (_hitCount > 0 && _cloakDamage[last].Tick == AuthoritativeTick)
            _cloakDamage[last] = new(AuthoritativeTick, _cloakDamage[last].Damage + damage);
        else
        {
            _cloakDamage[index] = new(AuthoritativeTick, damage);
            _hitCount++;
        }
        _damageTaken += damage;
        if (_damageTaken < ResolvedShipStats.HealthCapacity * GameConfig.CloakDamageFraction) return;
        EndCloak(AuthoritativeTick);
        RefreshPower();
    }

    private IReadOnlyList<CloakDamageSample> CaptureDamageWindow()
    {
        DiscardExpiredDamage(AuthoritativeTick);
        if (_hitCount == 0) return Array.Empty<CloakDamageSample>();
        var samples = new CloakDamageSample[_hitCount];
        for (var i = 0; i < samples.Length; i++)
            samples[i] = _cloakDamage[(_firstHit + i) % _cloakDamage.Length];
        return Array.AsReadOnly(samples);
    }

    private void RestoreHightech(ShipRuntimeState state, bool dead, GameplayCatalogues definitions)
    {
        var hightech = state.Hightech;
        if (!hightech.IsValid(state.AuthoritativeTick, dead, state.EnergyCurrent, state.ShieldCurrent,
                state.ShieldDowntimeDeadline, state.ToolEnergyConsumption) ||
            state.CloakDamage == null || state.CloakDamage.Count > GameConfig.CloakDamageWindowTicks ||
            state.CloakCooldownTicks < 0 || state.CloakCooldownTicks > long.MaxValue - state.AuthoritativeTick ||
            hightech.IsCloaked != (state.CloakOwner > 0) || !hightech.IsCloaked && state.CloakCooldownTicks != 0 ||
            !hightech.IsCloaked && (state.CloakDamage.Count > 0 || state.CloakAbilityId != "") ||
            IsEnemy && hightech != default)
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
            ResetDamageWindow();
            var previous = Math.Max(hightech.CloakStartTick - 1, state.AuthoritativeTick - _cloakDamage.Length);
            foreach (var sample in state.CloakDamage)
            {
                if (sample.Tick <= previous || sample.Tick > state.AuthoritativeTick ||
                    !double.IsFinite(sample.Damage) || sample.Damage <= 0 || !double.IsFinite(_damageTaken + sample.Damage))
                    throw new ArgumentException("Invalid restored cloak damage.");
                _cloakDamage[_hitCount++] = sample;
                _damageTaken += sample.Damage;
                previous = sample.Tick;
            }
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
