using System;
using System.Collections.Generic;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Scripts.ShipSystem;

public sealed partial class ShipRuntime
{
    private ItemEntityId?[] _equipmentSourceItems = Array.Empty<ItemEntityId?>();
    private StatContributionSource?[] _equipmentSources = Array.Empty<StatContributionSource?>();
    private EquipmentController? _coordinatedEquipment;

    private static ResolvedShipStats EquipmentStats(ShipDefinition definition, EquipmentController equipment,
        IReadOnlyList<ItemEntity?> slots) =>
        EquipmentStatCalculator.Calculate(definition.StatModifiers, definition.Mass, slots, equipment.Definitions)
            with { HealthCapacity = definition.Health };

    internal double? PreviewEquipmentMass(ShipDefinition definition, EquipmentController equipment, IReadOnlyList<ItemEntity?> slots)
    {
        // Replicas receive final totals and can be missing modifier sources or a matching equipment snapshot.
        if (_coordinatedEquipment == null && EquipmentStats(definition, equipment, equipment.EquipmentSnapshot.Slots).Mass != BaseStats.Mass)
            return null;
        return _stats.Preview(EquipmentStats(definition, equipment, slots), InstalledShipConfiguration.FromEquipment(slots)).Mass;
    }

    internal Action PrepareEquipmentChange(ShipDefinition definition, EquipmentController equipment, ItemEntity?[] slots, bool authoritative)
    {
        var sourceItems = _equipmentSourceItems.Length == slots.Length ? _equipmentSourceItems : new ItemEntityId?[slots.Length];
        var sources = _equipmentSources.Length == slots.Length ? _equipmentSources : new StatContributionSource?[slots.Length];
        var stats = authoritative ? EquipmentStats(definition, equipment, slots) : default;
        var configuration = InstalledShipConfiguration.FromEquipment(slots);
        var contributions = EquipmentStatCalculator.CaptureContributions(slots, modifiers: definition.StatModifiers);
        if (authoritative) ValidateConfiguration(stats, configuration);
        if (authoritative)
        {
            _stats.ValidateWeaponEquipment(slots);
            ValidateReloadCancellation();
            for (var i = 0; i < slots.Length; i++)
                if (slots[i]?.WeaponRuntimeState is { IsReloading: true, Revision: >= long.MaxValue - 1 })
                    throw new OverflowException("Cannot reconcile incoming weapon reload.");
        }
        Action?[]? grants = null;
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i] is not { } item || item.ItemDefinition.AbilityIds.Count == 0 || sourceItems[i] == item.Id) continue;
            var source = new StatContributionSource(StatContributionKind.Equipment, checked((long)item.Id.Value));
            grants ??= new Action?[slots.Length];
            grants[i] = AbilityGrants.PrepareSource(source, item.ItemDefinition.AbilityIds);
        }
        return () =>
        {
            _equipmentSourceItems = sourceItems;
            _equipmentSources = sources;
            ApplyEquipmentChange(equipment, slots, stats, configuration, contributions, grants, authoritative);
        };
    }

    private void ApplyEquipmentChange(EquipmentController equipment, ItemEntity?[] slots, ResolvedShipStats stats, InstalledShipConfiguration configuration, EquipmentStatContribution[] contributions, Action?[]? grants, bool authoritative)
    {
        if (authoritative) ReconcileTools(slots);
        for (var i = 0; i < slots.Length; i++)
            if (_equipmentSourceItems[i] != slots[i]?.Id && _equipmentSources[i] is { } previous)
                AbilityGrants.RemoveSource(previous);
        for (var i = 0; i < slots.Length; i++)
        {
            if (_equipmentSourceItems[i] == slots[i]?.Id) continue;
            _equipmentSourceItems[i] = slots[i]?.Id;
            _equipmentSources[i] = slots[i] is { } item && item.ItemDefinition.AbilityIds.Count != 0
                ? new StatContributionSource(StatContributionKind.Equipment, (long)item.Id.Value) : null;
            grants?[i]?.Invoke();
        }
        _stats.SetWeaponEquipment(authoritative ? slots : null);
        _coordinatedEquipment = authoritative ? equipment : null;
        if (!authoritative) return;
        if (IsCloaked && !AbilityGrants.Contains(_cloakAbilityId)) EndCloak(AuthoritativeTick);
        ApplyConfiguration(stats, configuration, publish: false);
        _stats.SetEquipmentContributions(contributions);
        CoordinateWeapons();
    }

    internal void ReleaseEquipmentGrants()
    {
        for (var i = 0; i < _equipmentSources.Length; i++)
            if (_equipmentSources[i] is { } source) AbilityGrants.RemoveSource(source);
        Array.Clear(_equipmentSources);
        Array.Clear(_equipmentSourceItems);
        _coordinatedEquipment = null;
        _stats.SetWeaponEquipment(null);
    }
}
