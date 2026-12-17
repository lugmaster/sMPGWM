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
    internal const int SlotFields = 14;
    private const int Quality = 10, Upgrades = 11, Cooldowns = 12, Runtimes = 13;

    internal static Array Encode(PlayerSession player)
    {
        var ship = player.ControlledShip;
        var cargo = ship?.InventoryController.InventorySnapshot;
        var loadout = ship?.EquipmentController.EquipmentSnapshot;
        using var inventory = cargo == null ? new Array() : EncodeSlots(cargo.Slots);
        using var equipment = loadout == null ? new Array() : EncodeSlots(loadout.Slots);
        using var groups = WeaponGroupSnapshotCodec.Encode(loadout?.WeaponGroupConfiguration ?? WeaponGroupConfiguration.Empty,
            loadout?.EquippedConsumables ?? System.Array.Empty<string>());
        return new Array
        {
            player.ControllingPeerId, player.ControlGeneration, ship?.EntityId ?? "",
            checked((long)(ship?.InventoryController.ItemContainer.Id.Value ?? 0)),
            checked((long)(ship?.EquipmentController.ItemContainer.Id.Value ?? 0)),
            cargo?.Revision ?? 0, loadout?.Revision ?? 0, inventory, equipment, groups
        };
    }

    internal static bool IsOldBinding(Array rows, PlayerSession player) => rows.Count == 10 &&
        rows[1].VariantType == Variant.Type.Int && rows[1].AsInt64() < player.ControlGeneration;

    internal static Array EncodeSlots(IReadOnlyList<ItemEntity?> slots)
    {
        var rows = new Array();
        for (var i = 0; i < slots.Count; i++)
        {
            using var row = slots[i] is { } item ? EncodeSlot(item) : new Array();
            rows.Add(row);
        }
        return rows;
    }

    private static Array EncodeSlot(ItemEntity item)
    {
        var data = GameplayDefinitions.Current;
        var quality = item.BaseDefinition is IngredientItemDefinition ingredient
            ? EquipmentUpgradeRules.Qualities(ingredient).GetIndexById(item.Quality!.Id) : -1;
        using var upgrades = new Array();
        for (var i = 0; i < item.Upgrades.Count; i++)
        {
            var upgrade = item.Upgrades[i];
            using var entry = new Array { data.Items.GetIndexById(upgrade.Ingredient.Id),
                EquipmentUpgradeRules.Qualities(upgrade.Ingredient).GetIndexById(upgrade.Quality.Id) };
            for (var j = 0; j < upgrade.Modifiers.Count; j++)
                entry.Add(data.Modifiers.GetIndexById(upgrade.Modifiers[j].Id));
            upgrades.Add(entry);
        }
        using var deadlines = new Array();
        foreach (var deadline in item.CooldownDeadlineTicks) deadlines.Add(deadline);
        using var runtimes = new Array();
        foreach (var runtime in item.RuntimeSlots)
        {
            using var slot = runtime == null ? new Array() :
                new Array { checked((long)runtime.Id.Value), data.Items.GetIndexById(runtime.DefinitionId), runtime.CooldownDeadlineTicks[0] };
            runtimes.Add(slot);
        }
        return new Array { checked((long)item.Id.Value), data.Items.GetIndexById(item.DefinitionId), item.Count,
            item.WeaponRuntimeState?.NextEligibleTick ?? (double)(item.ToolRuntimeState?.NextPulseTick ?? 0),
            item.WeaponRuntimeState?.Sequence ?? item.ToolRuntimeState?.Sequence ?? 0, item.WeaponRuntimeState?.LastAcceptedTick ?? -1,
            item.WeaponRuntimeState?.Revision ?? item.ToolRuntimeState?.Sequence ?? 0, item.WeaponRuntimeState?.Rounds ?? 0,
            item.WeaponRuntimeState?.ReloadStartTick ?? -1, item.WeaponRuntimeState?.ReloadDeadlineTick ?? -1,
            quality, upgrades, deadlines, runtimes };
    }

    internal static bool Apply(Array rows, PlayerSession player, System.Action? installAggregate = null)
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
        var ship = player.ControlledShip;
        if (ship == null ? rows[4].AsInt64() != 0 : rows[4].AsInt64() <= 0 || rows[4].AsInt64() == rows[3].AsInt64()) return false;
        var inventoryRevision = rows[5].AsInt64();
        var equipmentRevision = rows[6].AsInt64();
        if (inventoryRevision < 0 || equipmentRevision < 0 || inventoryRevision == long.MaxValue || equipmentRevision == long.MaxValue)
            return false;
        using var inventoryRows = rows[7].AsGodotArray();
        using var equipmentRows = rows[8].AsGodotArray();
        using var groupRows = rows[9].AsGodotArray();
        if (ship == null)
        {
            if (inventoryIdentity != 0 || equipmentIdentity != 0 || inventoryRevision != 0 || equipmentRevision != 0 ||
                inventoryRows.Count != 0 || equipmentRows.Count != 0 ||
                !WeaponGroupSnapshotCodec.TryDecode(groupRows, out var emptyGroups, out var emptyConsumables) ||
                emptyGroups.Bindings.Count != 0 || emptyConsumables.Length != 0) return false;
            installAggregate?.Invoke();
            player.ReplicaInventoryIdentity = 0;
            player.ReplicaEquipmentIdentity = 0;
            player.ReplicaGeneration = player.ControlGeneration;
            return true;
        }
        if (inventoryIdentity <= 0) return false;
        if (inventoryRows.Count < InventoryController.InitialCapacity || inventoryRows.Count > MaxInventorySlots ||
            equipmentRows.Count != ship.EquipmentSyncSlotCount) return false;
        var identities = new HashSet<long> { inventoryIdentity, equipmentIdentity };
        if (!DecodeSlots(inventoryRows, identities, out var inventorySlots) ||
            !DecodeSlots(equipmentRows, identities, out var equipmentSlots) ||
            !WeaponGroupSnapshotCodec.TryDecode(groupRows, out var groups, out var equippedConsumables)) return false;
        if (!ship.ApplyItemSyncState(inventorySlots, inventoryRevision, equipmentSlots, equipmentRevision, groups, equippedConsumables, installAggregate)) return false;
        player.ReplicaInventoryIdentity = inventoryIdentity;
        player.ReplicaEquipmentIdentity = equipmentIdentity;
        player.ReplicaGeneration = player.ControlGeneration;
        return true;
    }

    internal static bool DecodeSlots(Array rows, HashSet<long> identities, out ItemEntity?[] slots)
    {
        slots = [];
        if (rows.Count > MaxInventorySlots) return false;
        slots = new ItemEntity?[rows.Count];
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].VariantType != Variant.Type.Array) return false;
            using var row = rows[i].AsGodotArray();
            if (row.Count == 0) continue;
            if (row.Count != SlotFields || row[0].VariantType != Variant.Type.Int ||
                row[2].VariantType != Variant.Type.Int || row[3].VariantType != Variant.Type.Float ||
                row[Upgrades].VariantType != Variant.Type.Array) return false;
            for (var field = 4; field <= Quality; field++) if (row[field].VariantType != Variant.Type.Int) return false;
            var id = row[0].AsInt64();
            var count = row[2].AsInt64();
            if (id is <= 0 or long.MaxValue || !identities.Add(id) ||
                !TryResolve(row[1], GameplayDefinitions.Current.Items, out var definition) || count <= 0 || count > definition.StackLimit ||
                !TryDecodeItem(row, ItemEntityId.FromNetwork(id), definition, (int)count, out slots[i]) ||
                !DecodeAbilities(row, slots[i]!, identities)) return false;
            var next = row[3].AsDouble(); var sequence = row[4].AsInt64(); var last = row[5].AsInt64();
            if (!double.IsFinite(next) || next < 0 || next > SnapshotEnvelope.MaxTick || sequence < 0 || sequence == long.MaxValue ||
                last < -1 || last > SnapshotEnvelope.MaxTick) return false;
            if (slots[i]!.WeaponRuntimeState is { } state)
            {
                if (sequence == 0 ? last != -1 : last < 0 || next <= last) return false;
                if (row[7].AsInt64() < 0 || row[7].AsInt64() > int.MaxValue) return false;
                try { state.Restore(row[6].AsInt64(), next, sequence, last, row[7].AsInt32(), row[8].AsInt64(), row[9].AsInt64()); }
                catch (System.ArgumentException) { return false; }
            }
            else if (slots[i]!.ToolRuntimeState is { } tool)
            {
                if (next != (long)next || last != -1 || row[6].AsInt64() != sequence || row[7].AsInt64() != 0 ||
                    row[8].AsInt64() != -1 || row[9].AsInt64() != -1 || sequence > 0 && next == 0) return false;
                try { tool.Restore((long)next, sequence); }
                catch (System.ArgumentException) { return false; }
            }
            else if (next != 0 || sequence != 0 || last != -1 || row[6].AsInt64() != 0 || row[7].AsInt64() != 0 ||
                row[8].AsInt64() != -1 || row[9].AsInt64() != -1) return false;
        }
        return true;
    }

    private static bool DecodeAbilities(Array row, ItemEntity item, HashSet<long> identities)
    {
        if (row[Cooldowns].VariantType != Variant.Type.Array || row[Runtimes].VariantType != Variant.Type.Array) return false;
        using var deadlines = row[Cooldowns].AsGodotArray();
        using var runtimes = row[Runtimes].AsGodotArray();
        if (deadlines.Count != item.CooldownDeadlineTicks.Length || runtimes.Count != item.RuntimeSlots.Length) return false;
        for (var index = 0; index < deadlines.Count; index++)
        {
            if (deadlines[index].VariantType != Variant.Type.Int || deadlines[index].AsInt64() is < 0 or > SnapshotEnvelope.MaxTick)
                return false;
            item.CooldownDeadlineTicks[index] = deadlines[index].AsInt64();
        }
        for (var index = 0; index < runtimes.Count; index++)
        {
            if (runtimes[index].VariantType != Variant.Type.Array) return false;
            using var slot = runtimes[index].AsGodotArray();
            if (slot.Count == 0) continue;
            if (slot.Count != 3 || slot[0].VariantType != Variant.Type.Int || slot[2].VariantType != Variant.Type.Int ||
                slot[0].AsInt64() is <= 0 or long.MaxValue || !identities.Add(slot[0].AsInt64()) ||
                slot[2].AsInt64() is < 0 or > SnapshotEnvelope.MaxTick ||
                !TryResolve(slot[1], GameplayDefinitions.Current.Items, out var definition) || !item.CanInstall(index, definition))
                return false;
            var runtime = new ItemEntity(ItemEntityId.FromNetwork(slot[0].AsInt64()), definition, 1);
            runtime.CooldownDeadlineTicks[0] = slot[2].AsInt64();
            item.RuntimeSlots[index] = runtime;
        }
        return true;
    }

    private static bool TryDecodeItem(Array row, ItemEntityId id, ItemDefinition definition, int count, out ItemEntity? item)
    {
        item = null;
        IngredientQualityDefinition? quality = null;
        if (definition is IngredientItemDefinition ingredient)
        {
            if (!TryResolve(row[Quality], EquipmentUpgradeRules.Qualities(ingredient), out quality)) return false;
        }
        else if (row[Quality].AsInt64() != -1) return false;

        using var entries = row[Upgrades].AsGodotArray();
        if (entries.Count == 0) return ItemEntity.TryCreate(id, definition, count, quality, [], out item);
        var data = GameplayDefinitions.Current;
        if (definition.Tier is not { } tier || !data.EquipmentTiers.TryGetByTier(tier, out var capacity) ||
            entries.Count > (long)capacity.ShardSlots + capacity.StardustSlots) return false;
        var upgrades = new AppliedIngredient[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            if (entries[i].VariantType != Variant.Type.Array) return false;
            using var entry = entries[i].AsGodotArray();
            if (entry.Count < 2 || !TryResolve(entry[0], data.Items, out var source) || source is not IngredientItemDefinition applied ||
                !TryResolve(entry[1], EquipmentUpgradeRules.Qualities(applied), out var appliedQuality) ||
                entry.Count - 2 != EquipmentUpgradeRules.ModifierCount(appliedQuality)) return false;
            var modifiers = new EquipmentModifierDefinition[entry.Count - 2];
            for (var j = 0; j < modifiers.Length; j++)
                if (!TryResolve(entry[j + 2], data.Modifiers, out modifiers[j])) return false;
            upgrades[i] = new(applied, appliedQuality, modifiers);
        }
        return ItemEntity.TryCreate(id, definition, count, quality, upgrades, out item);
    }

    private static bool TryResolve<T>(Variant value, DefinitionSet<T> catalogue, out T definition) where T : GameplayDefinition
    {
        definition = null!;
        if (value.VariantType != Variant.Type.Int) return false;
        var index = value.AsInt64();
        if (index < 0 || index >= catalogue.All.Count) return false;
        definition = catalogue.All[(int)index];
        return true;
    }
}
