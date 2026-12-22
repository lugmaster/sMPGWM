using System;
using System.Collections.Generic;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.UiSystem.Items;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

internal static class InventoryProjection
{
    internal static int Count(InventorySnapshot snapshot, InventoryViewState state)
    {
        var category = state.SelectedCategoryId;
        var search = state.SearchText.Trim();
        var count = snapshot.EmptyAddresses.Count;
        foreach (var entry in snapshot.Occupied)
            if (InventoryFilter.Matches(entry.Entity.ItemDefinition, category, state.WeaponFilter, search)) count++;
        return count;
    }

    internal static IReadOnlyList<ItemCellBinding> Create(InventorySnapshot snapshot, InventoryViewState state)
    {
        var category = state.SelectedCategoryId;
        var search = state.SearchText.Trim();
        var matches = state.ProjectionMatches;
        matches.Clear();
        foreach (var entry in snapshot.Occupied)
        {
            var definition = entry.Entity.ItemDefinition;
            if (InventoryFilter.Matches(definition, category, state.WeaponFilter, search)) matches.Add(entry);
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
        matches.Sort((left, right) => Compare(left, right, state.CategorySort, category == "weapons"));
        var categoryAddresses = new int[matches.Count + snapshot.EmptyAddresses.Count];
        var index = 0;
        foreach (var entry in matches) categoryAddresses[index++] = entry.Address;
        foreach (var address in snapshot.EmptyAddresses) categoryAddresses[index++] = address;
        return new InventoryProjectedCells(snapshot, categoryAddresses, null, index);
    }

    internal static int Compare(InventoryEntry left, InventoryEntry right, InventorySort sort, bool weapons = false)
    {
        var a = left.Entity.ItemDefinition;
        var b = right.Entity.ItemDefinition;
        var byType = sort is InventorySort.Type or InventorySort.TypeAndTier;
        if (a.CategoryId != b.CategoryId && (byType || weapons && sort != InventorySort.Tier))
            return CompareTypes(a.CategoryId, b.CategoryId);
        if (byType && a is WeaponItemDefinition leftWeapon && b is WeaponItemDefinition rightWeapon)
        {
            var archetype = StringComparer.OrdinalIgnoreCase.Compare(leftWeapon.Archetype, rightWeapon.Archetype);
            if (archetype != 0) return archetype;
        }
        if (sort is InventorySort.Tier or InventorySort.TypeAndTier)
        {
            var tier = ItemCellAppearance.Tier(right.Entity).CompareTo(ItemCellAppearance.Tier(left.Entity));
            if (tier != 0) return tier;
        }
        if (a.Id == b.Id) return left.Entity.Id.Value.CompareTo(right.Entity.Id.Value);
        var order = StringComparer.OrdinalIgnoreCase.Compare(a.DisplayName, b.DisplayName);
        if (order != 0) return sort == InventorySort.NameDescending ? -order : order;
        order = StringComparer.Ordinal.Compare(a.Id, b.Id);
        return order != 0 ? order : left.Entity.Id.Value.CompareTo(right.Entity.Id.Value);
    }

    private static int CompareTypes(string left, string right)
    {
        var data = GameplayDefinitions.Current;
        var categories = data.ItemCategories;
        var a = categories.GetById(left).TabCategoryId;
        var b = categories.GetById(right).TabCategoryId;
        if (a == b) return categories.GetIndexById(left).CompareTo(categories.GetIndexById(right));
        if (a == null) return 1;
        if (b == null) return -1;
        return data.ItemTabs.GetIndexById(a).CompareTo(data.ItemTabs.GetIndexById(b));
    }

    internal static IReadOnlyList<ItemCellBinding> Create(InventorySnapshot snapshot)
    {
        var cells = new ItemCellBinding[snapshot.Capacity];
        var index = 0;
        foreach (var entry in snapshot.Occupied) cells[index++] = ItemCellBinding.Bag(entry.Address, entry.Entity, snapshot.Revision);
        foreach (var address in snapshot.EmptyAddresses) cells[index++] = ItemCellBinding.Bag(address, null, snapshot.Revision);
        return Array.AsReadOnly(cells);
    }
}
