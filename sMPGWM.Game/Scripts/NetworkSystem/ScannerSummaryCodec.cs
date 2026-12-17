using System;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.SensorSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class ScannerSummaryCodec
{
    // [revision, [[slot (-1 for built-in), fire groups, item or ship index, DPS]], [ability indices]]
    internal static Array Encode(ScannerSummary summary)
    {
        var data = GameplayDefinitions.Current;
        using var weapons = new Array();
        foreach (var weapon in summary.Weapons)
        {
            var index = weapon.Slot == ScannerWeaponSummary.BuiltInSlot
                ? data.Ships.GetIndexById(weapon.DefinitionId) : data.Items.GetIndexById(weapon.DefinitionId);
            using var row = new Array { weapon.Slot, weapon.Groups, index, weapon.SustainedDps };
            weapons.Add(row);
        }
        var ids = new int[summary.AbilityDefinitionIds.Length];
        for (var i = 0; i < ids.Length; i++)
            ids[i] = data.AbilityDefinitions.GetIndexById(summary.AbilityDefinitionIds[i]);
        return new Array { summary.Revision, weapons, ids };
    }

    internal static bool TryDecode(Array payload, GameplayCatalogues definitions, out ScannerSummary? summary)
    {
        summary = null;
        if (payload.Count != 3 || payload[0].VariantType != Variant.Type.Int || payload[0].AsInt64() <= 0 ||
            payload[1].VariantType != Variant.Type.Array || payload[2].VariantType != Variant.Type.PackedInt32Array) return false;
        using var rows = payload[1].AsGodotArray();
        var ids = payload[2].AsInt32Array();
        if (rows.Count > ScannerSummaryService.MaximumWeapons || ids.Length > definitions.AbilityDefinitions.All.Count) return false;
        var weapons = new ScannerWeaponSummary[rows.Count];
        var previousSlot = -1;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].VariantType != Variant.Type.Array) return false;
            using var row = rows[i].AsGodotArray();
            if (row.Count != 4 || row[0].VariantType != Variant.Type.Int || row[1].VariantType != Variant.Type.Int ||
                row[2].VariantType != Variant.Type.Int || row[3].VariantType != Variant.Type.Float) return false;
            var slot = row[0].AsInt64();
            var groups = row[1].AsInt64();
            var index = row[2].AsInt64();
            var dps = row[3].AsDouble();
            if (!double.IsFinite(dps) || dps < 0 || index < 0) return false;
            if (slot == ScannerWeaponSummary.BuiltInSlot)
            {
                if (rows.Count != 1 || groups != 1 || index >= definitions.Ships.All.Count) return false;
                var ship = definitions.Ships.All[(int)index];
                if (ship.Enemy == null) return false;
                weapons[i] = new(ScannerWeaponSummary.BuiltInSlot, 1, ship.Id, dps, ship.Enemy.Weapon.DamageSource);
                continue;
            }
            if (slot <= previousSlot || slot >= EquipmentSlotDefinition.Defaults.Count ||
                !EquipmentSlotDefinition.Defaults[(int)slot].IsWeaponSlot || groups is < 1 or > 3 ||
                index >= definitions.Items.All.Count || definitions.Items.All[(int)index] is not WeaponItemDefinition weapon) return false;
            previousSlot = (int)slot;
            weapons[i] = new(previousSlot, (byte)groups, weapon.Id, dps, weapon.DamageSource);
        }
        var abilities = new string[ids.Length];
        for (var i = 0; i < abilities.Length; i++)
        {
            if ((uint)ids[i] >= definitions.AbilityDefinitions.All.Count) return false;
            abilities[i] = definitions.AbilityDefinitions.All[ids[i]].Id;
            for (var j = 0; j < i; j++) if (abilities[j] == abilities[i]) return false;
        }
        summary = ScannerSummary.TakeOwnership(payload[0].AsInt64(), weapons, abilities);
        return true;
    }
}
