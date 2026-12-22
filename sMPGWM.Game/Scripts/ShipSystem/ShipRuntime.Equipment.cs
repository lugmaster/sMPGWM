using System;
using System.Collections.Generic;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    private ItemEntityId?[] _equipmentSourceItems = Array.Empty<ItemEntityId?>();
    private EquipmentController? _coordinatedEquipment;
    private ShipDefinition? _equipmentDefinition;
    private ItemEntity?[] _abilityEquipment = [];

    private static ResolvedShipStats EquipmentStats(ShipDefinition definition, EquipmentController equipment,
        IReadOnlyList<ItemEntity?> slots, bool weaponsEnabled) =>
        EquipmentStatCalculator.Calculate(definition.StatModifiers, definition.Mass, slots, equipment.Definitions, weaponsEnabled)
            with { HealthCapacity = definition.Health };

    internal double? PreviewEquipmentMass(ShipDefinition definition, EquipmentController equipment, IReadOnlyList<ItemEntity?> slots)
    {
        // Replicas receive final totals and can be missing modifier sources or a matching equipment snapshot.
        if (_coordinatedEquipment == null && EquipmentStats(definition, equipment, equipment.EquipmentSnapshot.Slots, WeaponSystemsEnabled).Mass != BaseStats.Mass)
            return null;
        return _stats.Preview(EquipmentStats(definition, equipment, slots, WeaponSystemsEnabled), InstalledShipConfiguration.FromEquipment(slots)).Mass;
    }

    internal Action PrepareEquipmentChange(ShipDefinition definition, EquipmentController equipment, ItemEntity?[] slots,
        bool authoritative, long transferTick = 0)
    {
        var stats = authoritative ? EquipmentStats(definition, equipment, slots, WeaponSystemsEnabled) : default;
        var configuration = authoritative ? InstalledShipConfiguration.FromEquipment(slots) : default;
        var contributions = authoritative ? EquipmentStatCalculator.CaptureContributions(slots, modifiers: definition.StatModifiers,
            weaponsEnabled: WeaponSystemsEnabled) : [];
        var changeTick = Math.Max(AuthoritativeTick, transferTick);
        var reactivation = WeaponReactivationTick;
        if (authoritative)
        {
            ValidateConfiguration(stats, configuration);
            _stats.ValidateWeaponEquipment(slots);
            ValidateReloadCancellation();
            for (var i = 0; i < slots.Length; i++)
            {
                if (slots[i]?.WeaponRuntimeState is { IsReloading: true, Revision: >= long.MaxValue - 1 })
                    throw new OverflowException("Cannot reconcile incoming weapon reload.");
                if (!WeaponSystemsEnabled && slots[i] is { ItemDefinition: WeaponItemDefinition weapon } item &&
                    (i >= _equipmentSourceItems.Length || _equipmentSourceItems[i] != item.Id))
                    reactivation = Math.Max(reactivation, WeaponReadyTick(changeTick, weapon, item.WeaponRuntimeState!));
            }
        }
        return () =>
        {
            if (_equipmentSourceItems.Length != slots.Length) _equipmentSourceItems = new ItemEntityId?[slots.Length];
            if (authoritative) ReconcileTools(slots);
            for (var i = 0; i < slots.Length; i++) _equipmentSourceItems[i] = slots[i]?.Id;
            _stats.SetWeaponEquipment(authoritative ? slots : null);
            _coordinatedEquipment = authoritative ? equipment : null;
            _equipmentDefinition = authoritative ? definition : null;
            if (authoritative && _blockGenerator != null && Array.IndexOf(slots, _blockGenerator) < 0)
            {
                ClearShieldBlock();
                Revision++;
            }
            if (authoritative && IsCloaked)
            {
                _cloakItem = FindProvider(slots, _cloakAbilityId, _cloakOwner, out _) ?? _cloakItem;
                if (!_abilityEquipment.AsSpan().SequenceEqual(slots)) EndCloak(changeTick);
            }
            _abilityEquipment = slots;
            if (!authoritative) return;
            if (reactivation != WeaponReactivationTick)
            {
                WeaponReactivationTick = reactivation;
                Revision++;
            }
            // Detached providers carry their own deadlines in the inventory snapshot.
            var before = _abilityCooldowns.Count;
            for (var i = before - 1; i >= 0; i--)
            {
                var cooldown = _abilityCooldowns[i];
                if (cooldown.Owner > 0 && FindProvider(slots, cooldown.AbilityId, cooldown.Owner, out _) == null)
                    _abilityCooldowns.RemoveAt(i);
            }
            if (_abilityCooldowns.Count != before) Revision++;
            ApplyConfiguration(stats, configuration, publish: false);
            _stats.SetEquipmentContributions(contributions);
            CoordinateWeapons();
        };
    }

    private static ItemEntity? FindProvider(IReadOnlyList<ItemEntity?> slots, string abilityId, long owner, out int index)
    {
        for (var i = 0; i < slots.Count; i++)
            if (slots[i] is { } item && item.TryGetAbility(abilityId, out var provider, out index) &&
                provider!.Id.Value == (ulong)owner) return provider;
        index = -1;
        return null;
    }

    internal void ReleaseEquipmentGrants()
    {
        _coordinatedEquipment = null;
        _equipmentDefinition = null;
        _abilityEquipment = [];
        _stats.SetWeaponEquipment(null);
    }
}
