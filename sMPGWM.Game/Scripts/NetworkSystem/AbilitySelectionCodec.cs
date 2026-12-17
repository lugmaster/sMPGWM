using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.EquipmentSystem;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class AbilitySelectionCodec
{
    internal static int SourceIndex(AbilitySourceKind kind, string key)
    {
        if (kind == AbilitySourceKind.Consumable)
            return GameplayDefinitions.Current.Items.GetIndexById(key);
        for (var i = 0; i < EquipmentSlotDefinition.Defaults.Count; i++)
            if (EquipmentSlotDefinition.Defaults[i].Key == key) return i;
        throw new ArgumentException("Unknown ability source slot.");
    }

    internal static bool Resolve(long ability, long kind, long index, out AbilitySelectionEntry entry)
    {
        entry = null!;
        var data = GameplayDefinitions.Current;
        if (ability < 0 || ability >= data.AbilityDefinitions.All.Count || index < 0) return false;
        var id = data.AbilityDefinitions.All[(int)ability].Id;
        if (kind == (int)AbilitySourceKind.Equipment && index < EquipmentSlotDefinition.Defaults.Count)
            entry = new(id, AbilitySourceKind.Equipment, EquipmentSlotDefinition.Defaults[(int)index].Key);
        else if (kind == (int)AbilitySourceKind.Consumable && index < data.Items.All.Count &&
            ItemHotbarPolicy.IsConsumable(data.Items.All[(int)index]) &&
            data.Items.All[(int)index].Abilities[0].AbilityId == id)
            entry = new(id, AbilitySourceKind.Consumable, data.Items.All[(int)index].Id);
        else return false;
        return true;
    }

    // [ability catalogue index, source kind, equipment slot or consumable catalogue index]
    internal static Godot.Collections.Array Encode(IReadOnlyList<AbilitySelectionEntry> entries)
    {
        var rows = new Godot.Collections.Array();
        foreach (var entry in entries)
        {
            using var row = new Godot.Collections.Array { GameplayDefinitions.Current.AbilityDefinitions.GetIndexById(entry.AbilityId),
                (int)entry.Kind, SourceIndex(entry.Kind, entry.Key) };
            rows.Add(row);
        }
        return rows;
    }

    internal static bool TryDecode(Godot.Collections.Array rows, out AbilitySelectionEntry[] entries)
    {
        entries = Array.Empty<AbilitySelectionEntry>();
        // This bounds player hotbar requests, not the ship's ability selection.
        if (rows.Count > ItemHotbarState.PositionCount) return false;
        var decoded = new AbilitySelectionEntry[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            using var value = rows[i];
            if (value.VariantType != Variant.Type.Array) return false;
            using var row = value.AsGodotArray();
            if (row.Count != 3 || row[0].VariantType != Variant.Type.Int ||
                row[1].VariantType != Variant.Type.Int || row[2].VariantType != Variant.Type.Int ||
                !Resolve(row[0].AsInt64(), row[1].AsInt64(), row[2].AsInt64(), out decoded[i])) return false;
        }
        entries = decoded;
        return true;
    }
}
