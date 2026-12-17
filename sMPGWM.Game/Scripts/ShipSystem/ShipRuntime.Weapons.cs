using System;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    private WeaponRuntimeState? _enemyWeapon;
    internal ulong EnemyWeaponId { get; private set; }

    private void InitializeEnemyWeapon(EnemyWeaponDefinition weapon)
    {
        var values = WeaponValueResolver.Resolve(weapon);
        _enemyWeapon = new(values.MagazineCapacity, values.ReloadDurationTicks);
        // Shot deduplication and spread need a stable identity even without an item.
        EnemyWeaponId = RuntimeIds.Next();
    }

    internal ShipWeaponController.Binding BindEnemyWeapon(EnemyWeaponDefinition weapon) =>
        new(EnemyWeaponId, _enemyWeapon!, WeaponValueResolver.Resolve(weapon), weapon.Range, weapon.SpreadDegrees,
            weapon.EnergyPerShot, weapon.Presentation.Index, 1, weapon.Targets, TargetCategories.None);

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

    private void CoordinateWeapons()
    {
        if (!_initialized || WeaponsAvailable) return;
        _enemyWeapon?.CancelReload();
        if (_coordinatedEquipment == null) return;
        var slots = _coordinatedEquipment.EquipmentSnapshot.Slots;
        for (var i = 0; i < slots.Count; i++) slots[i]?.WeaponRuntimeState?.CancelReload();
    }

    internal bool PrepareShotAdmission(ShipWeaponController.Binding binding, long tick, bool requested, out PreparedShotAdmission admission)
    {
        admission = default;
        var state = binding.State;
        var values = binding.Values;
        var eligible = values.AttackSpeed > 0 && requested && WeaponsAvailable && WeaponFixturePoints.Count != 0;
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

    internal bool CommitShotAdmission(PreparedShotAdmission admission)
    {
        var binding = admission.Binding;
        var state = binding.State;
        var tick = admission.Tick;
        if (!WeaponsAvailable || !state.CanAccept(tick, binding.Values.AttackSpeed)) return false;
        if (admission.EnergyCost == 0 && !IsCloaked)
            return state.TryAccept(tick, binding.Values.AttackSpeed, true, binding.Values.ReloadDurationTicks);
        var revision = Revision;
        _committing = true;
        try
        {
            if (!TrySpendEnergy(admission.EnergyCost)) return false;
            if (!state.TryAccept(tick, binding.Values.AttackSpeed, true, binding.Values.ReloadDurationTicks))
                throw new InvalidOperationException("Prepared shot admission became invalid.");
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
        if (!WeaponsAvailable) return;
        _enemyWeapon?.CompleteReload(tick);
        if (_coordinatedEquipment == null) return;
        var slots = _coordinatedEquipment.EquipmentSnapshot.Slots;
        for (var i = 0; i < slots.Count; i++) slots[i]?.WeaponRuntimeState?.CompleteReload(tick);
    }
}
