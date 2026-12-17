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
    // [revision, [[slot (-1 for built-in), fire groups, item or enemy definition ID, DPS, damage source ID]], [ability IDs]]
    internal static Array Encode(ScannerSummary summary)
    {
        using var weapons = new Array();
        foreach (var weapon in summary.Weapons)
        {
            using var row = new Array { weapon.Slot, weapon.Groups, weapon.DefinitionId, weapon.SustainedDps, weapon.DamageSource };
            weapons.Add(row);
        }
        var ids = new int[summary.AbilityDefinitionIds.Length];
        for (var i = 0; i < ids.Length; i++)
            ids[i] = GameplayDefinitions.Current.AbilityDefinitions.GetIndexById(summary.AbilityDefinitionIds[i]);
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
            if (row.Count != 5 || row[0].VariantType != Variant.Type.Int || row[1].VariantType != Variant.Type.Int ||
                row[2].VariantType != Variant.Type.String || row[3].VariantType != Variant.Type.Float ||
                row[4].VariantType != Variant.Type.String) return false;
            var slot = row[0].AsInt64();
            var groups = row[1].AsInt64();
            var id = row[2].AsString();
            var dps = row[3].AsDouble();
            var source = row[4].AsString();
            if (!double.IsFinite(dps) || dps < 0 || id.Length is < 1 or > 64 || source.Length is < 1 or > 64 ||
                !definitions.DamageSources.TryGetById(source, out _)) return false;
            if (slot == ScannerWeaponSummary.BuiltInSlot)
            {
                if (rows.Count != 1 || groups != 1 || !definitions.Ships.TryGetById(id, out var ship) ||
                    ship.Enemy?.Weapon.DamageSource != source) return false;
            }
            else if (slot <= previousSlot || slot >= EquipmentSlotDefinition.Defaults.Count ||
                !EquipmentSlotDefinition.Defaults[(int)slot].IsWeaponSlot || groups is < 1 or > 3 ||
                !definitions.Items.TryGetById(id, out var item) || item is not WeaponItemDefinition weapon ||
                weapon.DamageSource != source) return false;
            previousSlot = (int)slot;
            weapons[i] = new((int)slot, (byte)groups, id, dps, source);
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
