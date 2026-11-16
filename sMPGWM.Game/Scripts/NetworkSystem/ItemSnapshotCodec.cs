using sMPGWM.Scripts.GameplayDataSystem;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.WorldSystem;
using Array = Godot.Collections.Array;

namespace sMPGWM.Scripts.NetworkSystem;

internal static class ItemSnapshotCodec
{
    internal const int MaxInventorySlots = ItemContainer.MaxCapacity;

    internal static Array Encode(PlayerSession player)
    {
        using var inventory = player.Inventory is { } container ? EncodeSlots(container.Snapshot.Slots) : new Array();
        using var equipment = player.ControlledShip is { } ship ? EncodeSlots(ship.Equipment.Snapshot.Slots) : new Array();
        using var groups = WeaponGroupSnapshotCodec.Encode(player.ControlledShip?.Equipment.Snapshot.WeaponGroups ?? WeaponGroupConfiguration.Empty);
        return new Array
        {
            player.ControllingPeerId, player.ControlGeneration, player.ControlledShip?.EntityId ?? "",
            checked((long)(player.Inventory?.Container.Id.Value ?? 0)), checked((long)(player.ControlledShip?.Equipment.Container.Id.Value ?? 0)),
            player.Inventory?.Revision ?? 0, player.ControlledShip?.Equipment.Revision ?? 0,
            inventory, equipment, groups
        };
    }

    internal static bool IsOldBinding(Array rows, PlayerSession player) => rows.Count == 10 &&
        rows[1].VariantType == Variant.Type.Int && rows[1].AsInt64() < player.ControlGeneration;

    internal static Array EncodeSlots(IReadOnlyList<ItemEntity?> slots)
    {
        var rows = new Array();
        foreach (var item in slots)
        {
            using var row = item == null ? new Array() : new Array { checked((long)item.Id.Value), item.DefinitionId, item.Count,
                item.WeaponState?.NextEligibleTick ?? 0, item.WeaponState?.Sequence ?? 0, item.WeaponState?.LastAcceptedTick ?? -1,
                item.WeaponState?.Revision ?? 0, item.WeaponState?.Rounds ?? 0,
                item.WeaponState?.ReloadStartTick ?? -1, item.WeaponState?.ReloadDeadlineTick ?? -1 };
            rows.Add(row);
        }
        return rows;
    }

    internal static bool Apply(Array rows, PlayerSession player)
    {
        if (rows.Count != 10) return false;
        for (var i = 0; i < 7; i++)
            if (rows[i].VariantType != (i == 2 ? Variant.Type.String : Variant.Type.Int)) return false;
        if (rows[7].VariantType != Variant.Type.Array || rows[8].VariantType != Variant.Type.Array || rows[9].VariantType != Variant.Type.Array ||
            rows[0].AsInt64() != player.ControllingPeerId || rows[1].AsInt64() != player.ControlGeneration ||
            rows[2].AsString() != (player.ControlledShip?.EntityId ?? "")) return false;
        var inventoryIdentity = rows[3].AsInt64();
        var equipmentIdentity = rows[4].AsInt64();
        if (player.ReplicaGeneration == player.ControlGeneration &&
            (player.ReplicaInventoryIdentity != inventoryIdentity || player.ReplicaEquipmentIdentity != equipmentIdentity)) return false;
        var equipment = player.ControlledShip?.Equipment;
        if (equipment == null ? rows[4].AsInt64() != 0 : rows[4].AsInt64() <= 0 || rows[4].AsInt64() == rows[3].AsInt64()) return false;
        var inventoryRevision = rows[5].AsInt64();
        var equipmentRevision = rows[6].AsInt64();
        if (inventoryRevision < 0 || equipmentRevision < 0 || inventoryRevision == long.MaxValue || equipmentRevision == long.MaxValue)
            return false;
        using var inventoryRows = rows[7].AsGodotArray();
        using var equipmentRows = rows[8].AsGodotArray();
        using var groupRows = rows[9].AsGodotArray();
        if (player.Inventory is not { } inventory)
        {
            if (inventoryIdentity != 0 || equipmentIdentity != 0 || inventoryRevision != 0 || equipmentRevision != 0 ||
                inventoryRows.Count != 0 || equipmentRows.Count != 0 ||
                !WeaponGroupSnapshotCodec.TryDecode(groupRows, out var emptyGroups) || emptyGroups.Bindings.Count != 0) return false;
            player.ReplicaInventoryIdentity = 0;
            player.ReplicaEquipmentIdentity = 0;
            player.ReplicaGeneration = player.ControlGeneration;
            return true;
        }
        if (inventoryIdentity <= 0) return false;
        if (inventoryRows.Count < InventoryController.InitialCapacity || inventoryRows.Count > MaxInventorySlots ||
            equipmentRows.Count != (equipment?.Definitions.Count ?? 0)) return false;
        var identities = new HashSet<long>();
        if (!DecodeSlots(inventoryRows, identities, out var inventorySlots) ||
            !DecodeSlots(equipmentRows, identities, out var equipmentSlots) ||
            !WeaponGroupSnapshotCodec.TryDecode(groupRows, out var groups)) return false;
        if (equipment == null && groups.Bindings.Count != 0) return false;
        if (equipment != null)
            for (var i = 0; i < equipmentSlots.Length; i++)
                if (equipmentSlots[i] is { } item && (item.Count != 1 || !equipment.CanPlace(equipment.Definitions[i].Key, item.DefinitionId)))
                    return false;
        if (inventoryRevision < inventory.Revision || equipment != null && equipmentRevision < equipment.Revision) return true;
        var batch = equipment == null
            ? new[] { new ItemContainerConfirmation(inventory.Container, inventorySlots, inventoryRevision) }
            : new[] { new ItemContainerConfirmation(inventory.Container, inventorySlots, inventoryRevision),
                new ItemContainerConfirmation(equipment.Container, equipmentSlots, equipmentRevision) };
        System.Action? installGroups;
        try { installGroups = equipment?.PrepareWeaponGroupConfirmation(equipmentSlots, equipmentRevision, groups); }
        catch (System.ArgumentException) { return false; }
        if (!inventory.Items.Confirm(batch, installGroups)) return false;
        player.ReplicaInventoryIdentity = inventoryIdentity;
        player.ReplicaEquipmentIdentity = equipmentIdentity;
        player.ReplicaGeneration = player.ControlGeneration;
        return true;
    }

    internal static bool DecodeSlots(Array rows, HashSet<long> identities, out ItemEntity?[] slots)
    {
        slots = new ItemEntity?[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].VariantType != Variant.Type.Array) return false;
            using var row = rows[i].AsGodotArray();
            if (row.Count == 0) continue;
            if (row.Count != 10 || row[0].VariantType != Variant.Type.Int || row[1].VariantType != Variant.Type.String ||
                row[2].VariantType != Variant.Type.Int || row[3].VariantType != Variant.Type.Float ||
                row[4].VariantType != Variant.Type.Int || row[5].VariantType != Variant.Type.Int) return false;
            for (var field = 6; field < 10; field++) if (row[field].VariantType != Variant.Type.Int) return false;
            var id = row[0].AsInt64();
            var definitionId = row[1].AsString();
            var count = row[2].AsInt64();
            if (id <= 0 || !identities.Add(id) || definitionId.Length > 128 ||
                !GameplayDefinitions.Current.Items.TryGetById(definitionId, out var definition) || count <= 0 || count > definition.StackLimit) return false;
            slots[i] = new(ItemEntityId.FromNetwork(id), definition, (int)count);
            var next = row[3].AsDouble(); var sequence = row[4].AsInt64(); var last = row[5].AsInt64();
            if (!double.IsFinite(next) || next < 0 || next > SnapshotEnvelope.MaxTick || sequence < 0 || sequence == long.MaxValue ||
                last < -1 || last > SnapshotEnvelope.MaxTick || (sequence == 0 ? last != -1 : last < 0 || next <= last)) return false;
            if (slots[i]!.WeaponState is { } state)
            {
                if (row[7].AsInt64() < 0 || row[7].AsInt64() > int.MaxValue) return false;
                try { state.Restore(row[6].AsInt64(), next, sequence, last, row[7].AsInt32(), row[8].AsInt64(), row[9].AsInt64()); }
                catch (System.ArgumentException) { return false; }
            }
            else if (next != 0 || sequence != 0 || last != -1 || row[6].AsInt64() != 0 || row[7].AsInt64() != 0 ||
                row[8].AsInt64() != -1 || row[9].AsInt64() != -1) return false;
        }
        return true;
    }
}
