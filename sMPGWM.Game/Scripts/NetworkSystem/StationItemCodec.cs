using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class StationItemCodec
{
    private const int ItemShip = 2, InventorySlots = 7, EquipmentSlots = 8, ItemDefinition = 1;


    internal static Array EncodeItems(PlayerSession player, int entity)
    {
        var items = ItemSnapshotCodec.Encode(player);
        items[ItemShip] = entity;
        for (var field = InventorySlots; field <= EquipmentSlots; field++)
        {
            using var slots = items[field].AsGodotArray();
            foreach (var value in slots)
            {
                using var item = value.AsGodotArray();
                if (item.Count != 0) item[ItemDefinition] = GameplayDefinitions.Current.Items.GetIndexById(item[ItemDefinition].AsString());
            }
        }
        return items;
    }

    internal static bool DecodeItemReferences(Array items)
    {
        if (items.Count != 10 || items[ItemShip].VariantType != Variant.Type.Int ||
            items[ItemShip].AsInt64() is <= 0 or > int.MaxValue) return false;
        var definitions = GameplayDefinitions.Current.Items.All;
        // Validate every reference before rewriting the packet for the shared item confirmation codec.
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
                if (item.Count != 10 || item[ItemDefinition].VariantType != Variant.Type.Int ||
                    item[ItemDefinition].AsInt64() < 0 || item[ItemDefinition].AsInt64() >= definitions.Count) return false;
            }
        }
        for (var field = InventorySlots; field <= EquipmentSlots; field++)
        {
            using var slots = items[field].AsGodotArray();
            foreach (var value in slots)
            {
                using var item = value.AsGodotArray();
                if (item.Count != 0) item[ItemDefinition] = definitions[item[ItemDefinition].AsInt32()].Id;
            }
        }
        return true;
    }

}
