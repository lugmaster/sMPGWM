using System;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.StatSystem;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    internal readonly record struct EquippedWeapon(ItemEntityId Item, EffectiveWeaponValues Solo, EffectiveWeaponValues Grouped);
    private EquippedWeapon[]? _equippedWeapons;
    private EquipmentSnapshot? _weaponSnapshot;
    private long _resolvedWeaponRevision;
    private WeaponRuntimeState? _enemyWeapon;
    internal MountedTurrets? Turrets { get; }
    internal ulong EnemyWeaponId { get; private set; }
    public TargetCategories AttackPermissions { get; private set; }
    public long WeaponReactivationTick { get; private set; }
    public bool WeaponSystemsEnabled => WeaponReactivationTick == 0;

    private static bool ValidWeaponSettings(TargetCategories permissions, long reactivationTick) =>
        (permissions & ~(TargetCategories.Allied | TargetCategories.Neutral)) == 0 &&
        reactivationTick is >= 0 and <= SnapshotEnvelope.MaxTick;

    internal void SetAttackPermissions(TargetCategories permissions)
    {
        if (!ValidWeaponSettings(permissions, WeaponReactivationTick))
            throw new ArgumentOutOfRangeException(nameof(permissions));
        if (_disposed || IsEnemy || AttackPermissions == permissions) return;
        Revision = checked(Revision + 1);
        AttackPermissions = permissions;
        PublishChanges();
    }

    private long WeaponReadyTick(long tick, WeaponItemDefinition weapon, WeaponRuntimeState state)
    {
        var reload = Math.Max(ResolveWeaponValues(weapon).ReloadDurationTicks, state.ActiveReloadDurationTicks);
        if (tick > SnapshotEnvelope.MaxTick - reload) throw new OverflowException("Weapon activation exceeds the supported tick domain.");
        return Math.Max(tick + reload, checked((long)Math.Ceiling(state.NextEligibleTick)));
    }

    internal bool TryToggleWeaponSystems(long tick)
    {
        if (!_initialized || !IsAlive || IsEnemy || _coordinatedEquipment == null || _equipmentDefinition == null ||
            tick < AuthoritativeTick || tick < WeaponReactivationTick || tick > SnapshotEnvelope.MaxTick) return false;
        var slots = _coordinatedEquipment.EquipmentSnapshot.Slots;
        var enable = !WeaponSystemsEnabled;
        var next = enable ? 0 : checked(tick + GameConfig.WeaponReactivationCooldownTicks);
        if (next > SnapshotEnvelope.MaxTick) return false;
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i] is not { ItemDefinition: WeaponItemDefinition weapon, WeaponRuntimeState: { } state }) continue;
            if (!enable) next = Math.Max(next, WeaponReadyTick(tick, weapon, state));
            else if (state.Revision >= long.MaxValue - 1) return false;
        }

        var stats = EquipmentStats(_equipmentDefinition, _coordinatedEquipment, slots, enable);
        var contributions = EquipmentStatCalculator.CaptureContributions(slots, modifiers: _equipmentDefinition.StatModifiers,
            weaponsEnabled: enable);
        ValidateReloadCancellation();
        var revision = checked(Revision + 1);
        ApplyConfiguration(stats, InstalledShipConfiguration, publish: false);
        _stats.SetEquipmentContributions(contributions);
        WeaponReactivationTick = next;
        if (enable)
            for (var i = 0; i < slots.Count; i++)
                slots[i]?.WeaponRuntimeState?.ReloadFully(resetCooldown: false);
        Revision = revision;
        if (IsCloaked) EndCloak(tick);
        PublishChanges();
        return true;
    }

    private void InitializeEnemyWeapon(EnemyWeaponDefinition weapon)
    {
        var values = WeaponValueResolver.Resolve(weapon);
        _enemyWeapon = new(values.MagazineCapacity, values.ReloadDurationTicks);
        // Shot deduplication and spread need a stable identity even without an item.
        EnemyWeaponId = RuntimeIds.Next();
    }

    internal ShipWeaponController.Binding BindEnemyWeapon(EnemyWeaponDefinition weapon) =>
        new(EnemyWeaponId, _enemyWeapon!, WeaponValueResolver.Resolve(weapon), weapon.Range, weapon.SpreadDegrees,
            weapon.EnergyPerShot, weapon.Presentation.Index, 1, weapon.Targets, weapon.AffectedTargets,
            (float)(weapon.Projectile?.Flight.Speed ?? 0), weapon.Projectile?.Flight.DurationTicks ?? 0, weapon.Projectile);

    private ShipWeaponSyncState? CaptureEnemyWeapon() => _enemyWeapon is { } state
        ? new(EnemyWeaponId, state.Revision, state.NextEligibleTick, state.Sequence, state.LastAcceptedTick,
            state.Rounds, state.ReloadStartTick, state.ReloadDeadlineTick)
        : null;

    internal static void ValidateEnemyWeapon(ShipWeaponSyncState? saved, long completedTick)
    {
        if (saved is not { } state || state.Item is 0 or >= long.MaxValue || state.LastAcceptedTick > completedTick ||
            state.ReloadStartTick > completedTick || state.ReloadDeadlineTick >= 0 && state.ReloadDeadlineTick <= completedTick)
            throw new ArgumentException("Invalid restored enemy weapon identity or timing.");
    }

    private void RestoreEnemyWeapon(ShipWeaponSyncState? saved)
    {
        if ((_enemyWeapon != null) != saved.HasValue)
            throw new ArgumentException("Restored enemy weapon does not match the ship definition.");
        if (saved is not { } state) return;
        if (state.ReloadStartTick >= 0 && state.ReloadDeadlineTick - state.ReloadStartTick != _enemyWeapon!.ReloadDurationTicks)
            throw new ArgumentException("Restored enemy reload does not match its definition.");
        _enemyWeapon!.Restore(state.Revision, state.NextEligibleTick, state.Sequence, state.LastAcceptedTick,
            state.Rounds, state.ReloadStartTick, state.ReloadDeadlineTick);
        EnemyWeaponId = state.Item;
    }

    public long WeaponModifierRevision => _stats.WeaponRevision;
    public EffectiveWeaponValues ResolveWeaponValues(WeaponItemDefinition definition) => WeaponValueResolver.Resolve(definition, _stats);

    internal EffectiveWeaponValues ResolveEquippedWeaponValues(EquipmentSnapshot equipment, ItemEntity item, byte fireMask = 3)
    {
        ref readonly var weapon = ref GetEquippedWeapon(equipment, item);
        return (equipment.WeaponGroupConfiguration.SharedGroups & fireMask) != 0 ? weapon.Grouped : weapon.Solo;
    }

    internal ref readonly EquippedWeapon GetEquippedWeapon(EquipmentSnapshot equipment, ItemEntity item)
    {
        if (!ReferenceEquals(_weaponSnapshot, equipment) || _resolvedWeaponRevision != WeaponModifierRevision)
            RefreshEquippedWeapons(equipment);
        for (var i = 0; i < _equippedWeapons!.Length; i++)
            if (_equippedWeapons[i].Item == item.Id) return ref _equippedWeapons[i];
        throw new ArgumentException("Weapon does not belong to the equipment snapshot.", nameof(item));
    }

    private void RefreshEquippedWeapons(EquipmentSnapshot equipment)
    {
        var weapons = _equippedWeapons ??= new EquippedWeapon[WeaponSlotPolicy.MaxSlots];
        var count = 0;
        var bonus = 0d;
        for (var i = 0; i < equipment.Slots.Count; i++)
        {
            if (equipment.Slots[i] is not { ItemDefinition: WeaponItemDefinition weapon } item) continue;
            var values = ResolveWeaponValues(weapon);
            weapons[count++] = new(item.Id, values, values);
            bonus = weapon.SetBonusPercent;
        }
        Array.Clear(weapons, count, weapons.Length - count);
        if (equipment.WeaponGroupConfiguration.SharedGroups != 0)
        {
            weapons[0] = weapons[0] with { Grouped = weapons[0].Solo.PairedWith(weapons[1].Solo, bonus) };
            weapons[1] = weapons[1] with { Grouped = weapons[1].Solo.PairedWith(weapons[0].Solo, bonus) };
        }
        _weaponSnapshot = equipment;
        _resolvedWeaponRevision = WeaponModifierRevision;
    }

    internal EffectiveWeaponValues ResolveWeaponValues(TurretDefinition definition) => WeaponValueResolver.Resolve(definition, _stats);

    private void CoordinateWeapons()
    {
        if (!_initialized || CanReloadWeapons) return;
        _enemyWeapon?.CancelReload();
        if (_coordinatedEquipment == null) return;
        var slots = _coordinatedEquipment.EquipmentSnapshot.Slots;
        for (var i = 0; i < slots.Count; i++) slots[i]?.WeaponRuntimeState?.CancelReload();
    }

    internal bool PrepareShotAdmission(in ShipWeaponController.Binding binding, long tick, bool requested, out PreparedShotAdmission admission)
    {
        admission = default;
        var state = binding.State;
        var values = binding.Values;
        var eligible = values.AttackSpeed > 0 && requested && WeaponsAvailable;
        if (eligible && state.Capacity > 0 && state.Rounds == 0)
            state.TryStartReload(tick, values.ReloadDurationTicks);
        if (!eligible || !state.CanAccept(tick, binding.Values.AttackSpeed))
        {
            state.TryAccept(tick, binding.Values.AttackSpeed, eligible);
            return false;
        }
        state.ValidateAcceptance(tick, binding.Values.AttackSpeed, values.ReloadDurationTicks);
        var cost = binding.EnergyPerShot;
        if (cost > 0 && Energy.Current < cost)
        {
            state.TryAccept(tick, binding.Values.AttackSpeed, false);
            return false;
        }
        ValidateReloadCancellation();
        admission = new(binding, tick, cost);
        return true;
    }

    internal bool CommitShotAdmission(in PreparedShotAdmission admission, PreparedShotAdmission? partner = null)
    {
        var tick = admission.Tick;
        if (!WeaponsAvailable || !admission.CanCommit ||
            partner is { } second && (second.Tick != tick || !second.CanCommit)) return false;
        var cost = admission.EnergyCost + (partner?.EnergyCost ?? 0);
        if (partner == null && cost == 0 && !IsCloaked) return admission.Commit();
        var revision = Revision;
        _committing = true;
        try
        {
            if (!double.IsFinite(cost) || !TrySpendEnergy(cost)) return false;
            if (!admission.Commit() || partner?.Commit() == false)
                throw new InvalidOperationException("Prepared shot admission became invalid.");
            // A gun previously firing solo can have a different fractional cooldown.
            if (partner is { } paired) admission.State.SynchronizeCooldown(paired.State);
            Decloak(tick);
            CoordinateWeapons();
            return true;
        }
        finally
        {
            _committing = false;
            if (revision != Revision) PublishChanges();
        }
    }

    private void ValidateReloadCancellation()
    {
        if (_enemyWeapon is { IsReloading: true, Revision: >= long.MaxValue - 1 })
            throw new OverflowException("Cannot cancel enemy weapon reload.");
        if (_coordinatedEquipment == null) return;
        var slots = _coordinatedEquipment.EquipmentSnapshot.Slots;
        for (var i = 0; i < slots.Count; i++)
            if (slots[i]?.WeaponRuntimeState is { IsReloading: true, Revision: >= long.MaxValue - 1 })
                throw new OverflowException("Cannot cancel reload after a power change.");
    }

    internal void MaintainReloads(long tick)
    {
        CoordinateWeapons();
        if (!CanReloadWeapons) return;
        if (_enemyWeapon is { } enemy)
        {
            enemy.CompleteReload(tick);
            if (enemy.NeedsIdleReload(tick, GameConfig.WeaponIdleReloadDelayTicks)) enemy.TryStartReload(tick);
        }
        if (_coordinatedEquipment == null) return;
        var slots = _coordinatedEquipment.EquipmentSnapshot.Slots;
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i]?.WeaponRuntimeState is not { } state) continue;
            state.CompleteReload(tick);
            if (state.NeedsIdleReload(tick, GameConfig.WeaponIdleReloadDelayTicks))
                state.TryStartReload(tick, ResolveWeaponValues((WeaponItemDefinition)slots[i]!.ItemDefinition).ReloadDurationTicks);
        }
    }
}
