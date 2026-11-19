using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class AbilitySelectionCodec
{
    // Each row is [ability ID, source kind, source key]. Equipment keys refer to slots.
    internal static Godot.Collections.Array Encode(IReadOnlyList<AbilitySelectionEntry> entries)
    {
        var rows = new Godot.Collections.Array();
        foreach (var entry in entries)
        {
            using var row = new Godot.Collections.Array { entry.AbilityId, (int)entry.Kind, entry.Key };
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
            if (row.Count != 3 || row[0].VariantType != Variant.Type.String ||
                row[1].VariantType != Variant.Type.Int || row[2].VariantType != Variant.Type.String) return false;
            var ability = row[0].AsString();
            var kind = row[1].AsInt64();
            var key = row[2].AsString();
            if (ability.Length is < 1 or > 64 || kind < 0 || kind > (int)AbilitySourceKind.Consumable ||
                !new AbilitySource((AbilitySourceKind)kind, key,
                    kind is (int)AbilitySourceKind.Equipment or (int)AbilitySourceKind.Consumable ? 1 : 0).IsValid)
                return false;
            decoded[i] = new(ability, (AbilitySourceKind)kind, key);
        }
        entries = decoded;
        return true;
    }
}
