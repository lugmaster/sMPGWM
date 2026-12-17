using System;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.SensorSystem;

public sealed class ScannerSummaryService
{
    public const int MaximumWeapons = EquipmentSystem.WeaponSlotPolicy.MaxSlots;
    private ShipController? _target;
    private long _weaponsRevision = -1;
    private long _selectionRevision = -1;
    private long _revision;
    private ScannerSummary? _summary;

    public ScannerSummary GetSummary(ShipController target)
    {
        var weaponsRevision = target.ShipWeaponController.EffectiveRevision;
        var selectionRevision = target.ShipRuntime.IsEnemy ? 0 : target.AbilitySelection.Revision;
        if (ReferenceEquals(target, _target) && weaponsRevision == _weaponsRevision &&
            selectionRevision == _selectionRevision && _summary != null) return _summary;
        var weapons = ReadWeapons(target);
        var abilities = ReadAbilities(target);
        _target = target;
        _weaponsRevision = weaponsRevision;
        _selectionRevision = selectionRevision;
        return _summary = ScannerSummary.TakeOwnership(checked(++_revision), weapons, abilities);
    }

    private static string[] ReadAbilities(ShipController target)
    {
        if (target.Definition.Enemy is { } enemy)
        {
            var ids = new string[enemy.Abilities.Count];
            for (var i = 0; i < ids.Length; i++) ids[i] = enemy.Abilities[i].Ability;
            return ids;
        }
        var entries = target.AbilitySelection.Entries;
        var abilities = new string[Math.Min(entries.Count, GameplayDefinitions.Current.AbilityDefinitions.All.Count)];
        var count = 0;
        foreach (var entry in entries)
        {
            var duplicate = false;
            for (var i = 0; i < count; i++) if (abilities[i] == entry.AbilityId) { duplicate = true; break; }
            if (duplicate) continue;
            abilities[count++] = entry.AbilityId;
        }
        Array.Resize(ref abilities, count);
        return abilities;
    }

    private static ScannerWeaponSummary[] ReadWeapons(ShipController target)
    {
        if (target.Definition.Enemy is { } enemy)
        {
            var weapon = target.ShipWeaponController.GetBinding(0);
            return [new(ScannerWeaponSummary.BuiltInSlot, weapon.Groups, target.Definition.Name,
                weapon.Values.SustainedDps, enemy.Weapon.DamageSource)];
        }
        var snapshot = target.EquipmentController.EquipmentSnapshot;
        var weapons = new ScannerWeaponSummary[MaximumWeapons];
        var count = 0;
        foreach (var binding in snapshot.WeaponGroupConfiguration.Bindings)
        {
            if (!binding.Primary && !binding.Secondary || snapshot.Slots[binding.Slot] is not { ItemDefinition: WeaponItemDefinition definition } item ||
                item.Id != binding.Item) continue;
            weapons[count++] = new(binding.Slot, (byte)((binding.Primary ? 1 : 0) | (binding.Secondary ? 2 : 0)),
                definition.Id, target.ShipWeaponController.GetEffectiveValues(binding.Slot).SustainedDps, definition.DamageSource);
        }
        Array.Resize(ref weapons, count);
        return weapons;
    }

    public void Clear()
    {
        _target = null;
        _summary = null;
        _weaponsRevision = _selectionRevision = -1;
    }
}
