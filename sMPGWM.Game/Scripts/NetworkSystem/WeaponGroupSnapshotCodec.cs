using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class WeaponGroupSnapshotCodec
{
    internal static Array Encode(WeaponGroupConfiguration configuration, IReadOnlyList<string> equippedConsumables)
    {
        using var rows = new Array();
        foreach (var binding in configuration.Bindings)
        {
            using var row = new Array { binding.Slot, checked((long)binding.Item.Value), binding.Primary, binding.Secondary };
            rows.Add(row);
        }
        using var consumables = new Array();
        for (var index = 0; index < equippedConsumables.Count; index++)
            consumables.Add(GameplayDefinitions.Current.Items.GetIndexById(equippedConsumables[index]));
        return new Array { rows, consumables };
    }

    internal static bool TryDecode(Array payload, out WeaponGroupConfiguration configuration, out string[] equippedConsumables)
    {
        configuration = WeaponGroupConfiguration.Empty;
        equippedConsumables = System.Array.Empty<string>();
        if (payload.Count != 2 || payload[0].VariantType != Variant.Type.Array || payload[1].VariantType != Variant.Type.Array)
            return false;
        using var rows = payload[0].AsGodotArray();
        using var consumables = payload[1].AsGodotArray();
        if (rows.Count > WeaponSlotPolicy.MaxSlots || consumables.Count > ToolSlotPolicy.MaxSlots) return false;
        if (consumables.Count > 0) equippedConsumables = new string[consumables.Count];
        for (var i = 0; i < consumables.Count; i++)
        {
            if (consumables[i].VariantType != Variant.Type.Int) return false;
            var index = consumables[i].AsInt64();
            var items = GameplayDefinitions.Current.Items.All;
            if (index < 0 || index >= items.Count || items[(int)index] is not ConsumableItemDefinition item) return false;
            for (var j = 0; j < i; j++) if (equippedConsumables[j] == item.Id) return false;
            equippedConsumables[i] = item.Id;
        }
        var bindings = new WeaponGroupBinding[rows.Count];
        var previousSlot = -1;
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].VariantType != Variant.Type.Array) return false;
            using var row = rows[i].AsGodotArray();
            if (row.Count != 4 || row[0].VariantType != Variant.Type.Int || row[1].VariantType != Variant.Type.Int ||
                row[2].VariantType != Variant.Type.Bool || row[3].VariantType != Variant.Type.Bool) return false;
            var slot = row[0].AsInt64();
            var item = row[1].AsInt64();
            if (slot <= previousSlot || slot >= ItemContainer.MaxCapacity || item <= 0) return false;
            previousSlot = (int)slot;
            bindings[i] = new WeaponGroupBinding((int)slot, ItemEntityId.FromNetwork(item), row[2].AsBool(), row[3].AsBool());
        }
        try { configuration = new WeaponGroupConfiguration(bindings); }
        catch (System.ArgumentException) { return false; }
        return true;
    }
}
