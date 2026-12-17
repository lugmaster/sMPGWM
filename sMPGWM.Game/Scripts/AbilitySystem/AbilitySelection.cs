using System;
using System.Collections.Generic;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.AbilitySystem;

public sealed class AbilitySelection
{
    private readonly ShipController _ship;
    public IReadOnlyList<AbilitySelectionEntry> Entries { get; private set; } = Array.Empty<AbilitySelectionEntry>();
    public long Revision { get; private set; }

    internal AbilitySelection(ShipController ship) => _ship = ship;

    public void Replace(IReadOnlyList<AbilitySelectionEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var next = new AbilitySelectionEntry[entries.Count];
        var count = 0;
        foreach (var entry in entries)
        {
            if (entry == null || string.IsNullOrWhiteSpace(entry.AbilityId) ||
                !GameplayDefinitions.Current.AbilityDefinitions.TryGetById(entry.AbilityId, out var definition) ||
                !ValidSelector(entry) || entry.Kind == AbilitySourceKind.AllShips && definition.Availability != AbilityAvailability.AllShips)
                throw new ArgumentException("Invalid ability selection entry.", nameof(entries));
            var duplicate = false;
            for (var i = 0; i < count; i++)
                if (next[i] == entry) { duplicate = true; break; }
            if (!duplicate) next[count++] = entry;
        }
        if (Entries.Count == count)
        {
            var same = true;
            for (var i = 0; i < count; i++)
                if (Entries[i] != next[i]) { same = false; break; }
            if (same) return;
        }
        if (count != next.Length) Array.Resize(ref next, count);
        var revision = checked(Revision + 1);
        Entries = Array.AsReadOnly(next);
        Revision = revision;
    }

    private bool ValidSelector(AbilitySelectionEntry entry) => entry.Kind switch
    {
        AbilitySourceKind.Equipment => entry.Key is { Length: > 0 and <= 64 } && _ship.EquipmentController.FindSlot(entry.Key) >= 0,
        AbilitySourceKind.Grant => AbilitySource.Grant(entry.Key).IsValid,
        AbilitySourceKind.Consumable => GameplayDefinitions.Current.Items.TryGetById(entry.Key, out var item) &&
            ItemSystem.Hotbar.ItemHotbarPolicy.IsConsumable(item.CategoryName) && Provides(item.AbilityIds, entry.AbilityId),
        AbilitySourceKind.AllShips => entry.Key == "",
        _ => false
    };

    private static bool Provides(IReadOnlyList<string> abilities, string ability)
    {
        for (var i = 0; i < abilities.Count; i++) if (abilities[i] == ability) return true;
        return false;
    }

    public bool Contains(string abilityId, AbilitySource source)
    {
        if (!source.IsValid) return false;
        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            if (entry.AbilityId == abilityId && entry.Kind == source.Kind && entry.Key == source.Key) return true;
        }
        return false;
    }

    public bool TryGetSource(string abilityId, out AbilitySource source)
    {
        for (var i = 0; i < Entries.Count; i++)
        {
            var entry = Entries[i];
            if (entry.AbilityId == abilityId && TryGetSource(entry, out source)) return true;
        }
        source = default;
        return false;
    }

    public bool TryGetSource(AbilitySelectionEntry entry, out AbilitySource source)
    {
        source = default;
        var selected = false;
        for (var i = 0; i < Entries.Count; i++)
            if (Entries[i] == entry) { selected = true; break; }
        if (!selected) return false;
        switch (entry.Kind)
        {
            case AbilitySourceKind.Consumable:
                if (!ItemSystem.Hotbar.ItemHotbarPolicy.IsEquipped(_ship.EquipmentController, entry.Key)) return false;
                var inventory = _ship.InventoryController.InventorySnapshot.Slots;
                for (var index = 0; index < inventory.Count; index++)
                {
                    var consumable = inventory[index];
                    if (consumable == null || consumable.DefinitionId != entry.Key ||
                        !Provides(consumable.ItemDefinition.AbilityIds, entry.AbilityId)) continue;
                    source = AbilitySource.Consumable(entry.Key, checked((long)consumable.Id.Value));
                    return true;
                }
                return false;
            case AbilitySourceKind.Equipment:
                var slot = _ship.EquipmentController.FindSlot(entry.Key);
                if (slot < 0 || _ship.EquipmentController.EquipmentSnapshot.Slots[slot] is not { } item) return false;
                var ids = item.ItemDefinition.AbilityIds;
                for (var i = 0; i < ids.Count; i++)
                {
                    if (ids[i] != entry.AbilityId) continue;
                    source = AbilitySource.Equipment(entry.Key, checked((long)item.Id.Value));
                    return true;
                }
                return false;
            case AbilitySourceKind.Grant:
                if (!_ship.ShipRuntime.AbilityGrants.ContainsSource(entry.Key, entry.AbilityId)) return false;
                source = AbilitySource.Grant(entry.Key);
                return true;
            case AbilitySourceKind.AllShips:
                source = AbilitySource.AllShips;
                return true;
            default:
                return false;
        }
    }
}
