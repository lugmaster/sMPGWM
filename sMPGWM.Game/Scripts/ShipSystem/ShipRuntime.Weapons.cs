using System;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WeaponSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    private void CoordinateWeapons()
    {
        if (!_initialized || WeaponsAvailable || _coordinatedEquipment == null) return;
        var slots = _coordinatedEquipment.Snapshot.Slots;
        for (var i = 0; i < slots.Count; i++) slots[i]?.WeaponState?.CancelReload();
    }

    internal bool PrepareShotAdmission(ShipWeaponController.Binding binding, long tick, bool requested, out PreparedShotAdmission admission)
    {
        admission = default;
        var state = binding.Item.WeaponState!;
        var eligible = requested && WeaponsAvailable && WeaponFixturePoints.Count != 0;
        if (eligible && binding.Definition.Supply is AmmunitionSupplyDefinition && state.Rounds == 0)
            state.TryStartReload(tick);
        if (!eligible || !state.CanAccept(tick, binding.Definition.AttackSpeed))
        {
            state.TryAccept(tick, binding.Definition.AttackSpeed, eligible);
            return false;
        }
        state.ValidateAcceptance(tick, binding.Definition.AttackSpeed);
        var cost = binding.Definition.Supply is EnergySupplyDefinition energy ? energy.EnergyPerShot : 0;
        if (Energy.Current < cost)
        {
            state.TryAccept(tick, binding.Definition.AttackSpeed, false);
            return false;
        }
        ValidateReloadCancellation();
        admission = new(binding, tick, cost);
        return true;
    }

    internal bool CommitShotAdmission(PreparedShotAdmission admission)
    {
        var binding = admission.Binding;
        var state = binding.Item.WeaponState!;
        var tick = admission.Tick;
        if (!WeaponsAvailable || !state.CanAccept(tick, binding.Definition.AttackSpeed) || Energy.Current < admission.EnergyCost) return false;
        var revision = Revision;
        _committing = true;
        try
        {
            if (!TrySpendEnergy(admission.EnergyCost)) return false;
            if (!state.TryAccept(tick, binding.Definition.AttackSpeed, true))
                throw new InvalidOperationException("Prepared shot admission became invalid.");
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
        if (_coordinatedEquipment == null) return;
        var slots = _coordinatedEquipment.Snapshot.Slots;
        for (var i = 0; i < slots.Count; i++)
            if (slots[i]?.WeaponState is { IsReloading: true, Revision: >= long.MaxValue - 1 })
                throw new OverflowException("Cannot cancel reload after a power change.");
    }

    internal void MaintainReloads(long tick)
    {
        CoordinateWeapons();
        if (!WeaponsAvailable || _coordinatedEquipment == null) return;
        var slots = _coordinatedEquipment.Snapshot.Slots;
        for (var i = 0; i < slots.Count; i++) slots[i]?.WeaponState?.CompleteReload(tick);
    }
}
