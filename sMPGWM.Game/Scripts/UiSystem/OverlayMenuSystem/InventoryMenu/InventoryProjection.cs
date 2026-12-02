using System;
using System.Collections.Generic;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

internal static class InventoryProjection
{
    internal static IReadOnlyList<ItemCellBinding> Create(InventorySnapshot snapshot, InventoryViewState state)
    {
        var category = state.SelectedCategoryId;
        var search = state.SearchText.Trim();
        var matches = state.ProjectionMatches;
        matches.Clear();
        foreach (var entry in snapshot.Occupied)
        {
            var definition = entry.Entity.ItemDefinition;
            if ((category == null || (category == "weapons"
                    ? (definition.CategoryId == "light_weapon" && state.WeaponFilter is 0 or 1) ||
                      (definition.CategoryId == "medium_weapon" && state.WeaponFilter is 0 or 2) ||
                      (definition.CategoryId == "heavy_weapon" && state.WeaponFilter is 0 or 3)
                    : GameplayDefinitions.Current.ItemCategories.GetById(definition.CategoryId).TabCategoryId == category)) &&
                definition.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase)) matches.Add(entry);
        }
        state.Reconcile(snapshot);
        if (state.SelectedTab == 0)
        {
            var byId = state.ProjectionEntries;
            byId.Clear();
            foreach (var entry in matches) byId.Add(entry.Entity.Id, entry);
            var addresses = new int[snapshot.Capacity];
            var visualSlots = new int[snapshot.Capacity];
            var count = 0;
            var empty = 0;
            for (var slot = 0; slot < state.Layout.Count; slot++)
            {
                var id = state.Layout[slot];
                if (id.HasValue && byId.TryGetValue(id.Value, out var entry))
                {
                    addresses[count] = entry.Address;
                    visualSlots[count++] = slot;
                }
                else if (!id.HasValue)
                {
                    addresses[count] = snapshot.EmptyAddresses[empty++];
                    visualSlots[count++] = slot;
                }
            }
            return new InventoryProjectedCells(snapshot, addresses, visualSlots, count);
        }
        matches.Sort((left, right) =>
        {
            if (category == "weapons")
            {
                var categoryOrder = WeaponOrder(left.Entity.ItemDefinition.CategoryId).CompareTo(WeaponOrder(right.Entity.ItemDefinition.CategoryId));
                if (categoryOrder != 0) return categoryOrder;
            }
            return Compare(left, right, state.CategorySort);
        });
        var categoryAddresses = new int[matches.Count + snapshot.EmptyAddresses.Count];
        var index = 0;
        foreach (var entry in matches) categoryAddresses[index++] = entry.Address;
        foreach (var address in snapshot.EmptyAddresses) categoryAddresses[index++] = address;
        return new InventoryProjectedCells(snapshot, categoryAddresses, null, index);
    }

    internal static int Compare(InventoryEntry left, InventoryEntry right, int sort)
    {
        if (left.Entity.DefinitionId == right.Entity.DefinitionId)
            return left.Entity.Id.Value.CompareTo(right.Entity.Id.Value);
        var order = StringComparer.OrdinalIgnoreCase.Compare(left.Entity.ItemDefinition.DisplayName, right.Entity.ItemDefinition.DisplayName);
        if (order != 0) return sort == 1 ? -order : order;
        order = StringComparer.Ordinal.Compare(left.Entity.DefinitionId, right.Entity.DefinitionId);
        return order != 0 ? order : left.Entity.Id.Value.CompareTo(right.Entity.Id.Value);
    }

    private static int WeaponOrder(string categoryId) => categoryId switch
    {
        "light_weapon" => 1,
        "medium_weapon" => 2,
        "heavy_weapon" => 3,
        _ => 0
    };

    internal static IReadOnlyList<ItemCellBinding> Create(InventorySnapshot snapshot)
    {
        var cells = new ItemCellBinding[snapshot.Capacity];
        var index = 0;
        foreach (var entry in snapshot.Occupied) cells[index++] = ItemCellBinding.Bag(entry.Address, entry.Entity, snapshot.Revision);
        foreach (var address in snapshot.EmptyAddresses) cells[index++] = ItemCellBinding.Bag(address, null, snapshot.Revision);
        return Array.AsReadOnly(cells);
    }
}
