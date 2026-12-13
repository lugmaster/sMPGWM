using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class StationItemCodec
{
    private const int ItemShip = 2, InventorySlots = 7, EquipmentSlots = 8;

    internal static Array EncodeItems(PlayerSession player, int entity)
    {
        var items = ItemSnapshotCodec.Encode(player);
        items[ItemShip] = entity;
        return items;
    }

    // A station item cannot simultaneously belong to the player's cargo or equipment.
    internal static bool ValidateOwnerItems(Array items, HashSet<long> identities)
    {
        if (items.Count != 10 || items[ItemShip].VariantType != Variant.Type.Int ||
            items[ItemShip].AsInt64() is <= 0 or > int.MaxValue) return false;
        for (var field = InventorySlots; field <= EquipmentSlots; field++)
        {
            if (items[field].VariantType != Variant.Type.Array) return false;
            using var slots = items[field].AsGodotArray();
            if (slots.Count > ItemContainer.MaxCapacity) return false;
            foreach (var value in slots)
            {
                if (value.VariantType != Variant.Type.Array) return false;
                using var item = value.AsGodotArray();
                if (item.Count == 0) continue;
                if (item.Count != ItemSnapshotCodec.SlotFields || item[0].VariantType != Variant.Type.Int ||
                    !identities.Add(item[0].AsInt64())) return false;
            }
        }
        return true;
    }
}
