using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using sMPGWM.Scripts.GameplayDataSystem;
using System;
using System.Collections.Generic;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.EquipmentSystem;
public sealed class EquipmentController : IDisposable, IEquipmentView
{
    private static readonly ContextLogger Log = new(nameof(EquipmentController));

    private bool _disposed;
    private WeaponGroupConfiguration _weaponGroups = WeaponGroupConfiguration.Empty;
    internal Func<ItemEntity?[], Action?>? PrepareShipChange { get; set; }

    public IReadOnlyList<string> EquippedConsumables { get; private set; } = Array.Empty<string>();
    public IReadOnlyList<EquipmentSlotDefinition> Definitions { get; }
    public ItemStore ItemStore { get; }
    public ItemContainer ItemContainer { get; }
    private EquipmentSnapshot? _snapshot;
    private ItemEntity?[]? _snapshotEntities;
    public EquipmentSnapshot EquipmentSnapshot => _snapshot is { } snapshot && snapshot.Revision == ItemContainer.Revision && ReferenceEquals(snapshot.WeaponGroupConfiguration, _weaponGroups) &&
        (_disposed || ReferenceEquals(_snapshotEntities, ItemContainer.Entities))
        ? snapshot : _snapshot = new EquipmentSnapshot(ItemContainer.Revision, _snapshotEntities = ItemContainer.Entities, _weaponGroups, EquippedConsumables);
    public long Revision => _disposed ? EquipmentSnapshot.Revision : ItemContainer.Revision;
    public event Action<EquipmentSnapshot>? Changed;
    internal TransferResult Availability => _disposed ? TransferResult.Disposed :
        ItemStore.Publishing ? TransferResult.PublicationInProgress : TransferResult.Success;

    public EquipmentController()
        : this(new ItemStore()) { }

    public EquipmentController(ItemStore itemStore) : this(itemStore, EquipmentSlotDefinition.Defaults) { }

    public EquipmentController(ItemStore itemStore, IReadOnlyList<EquipmentSlotDefinition> definitions)
    {
        ItemStore = itemStore;
        ArgumentNullException.ThrowIfNull(definitions);
        if (definitions.Count == 0 || definitions.Count > ItemContainer.MaxCapacity)
            throw new ArgumentException("Invalid equipment layout.", nameof(definitions));
        if (ReferenceEquals(definitions, EquipmentSlotDefinition.Defaults))
        {
            for (var i = 0; i < definitions.Count; i++) ValidateCategory(definitions[i].AcceptedCategory);
            Definitions = definitions;
        }
        else
        {
            var copy = new EquipmentSlotDefinition[definitions.Count];
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var singletonCategories = new HashSet<string>(StringComparer.Ordinal);
            var hightechSlots = 0;
            var weaponSlots = 0;
            for (var i = 0; i < copy.Length; i++)
            {
                var definition = definitions[i];
                if (definition == null || string.IsNullOrWhiteSpace(definition.Key) || definition.Key.Length > 64 || !keys.Add(definition.Key))
                    throw new ArgumentException("Invalid or duplicate equipment slot key.", nameof(definitions));
                ValidateCategory(definition.AcceptedCategory);
                if (definition.AcceptedCategory == "hightech_slot" && ++hightechSlots > 2 ||
                    definition.IsWeaponSlot && ++weaponSlots > WeaponSlotPolicy.MaxSlots)
                    throw new ArgumentException("Too many high-tech or weapon slots.", nameof(definitions));
                var component = definition.ComponentCategory;
                if (component is "mining_lasers" or "repairing_lasers" or "engine" or "hull" or "shield_generator" or "reactor" or "battery" or "tool_fixture" or "radar_scanner" &&
                    !singletonCategories.Add(component))
                    throw new ArgumentException("Duplicate singleton component category.", nameof(definitions));
                copy[i] = definition;
            }
            Definitions = Array.AsReadOnly(copy);
        }
        ItemContainer = itemStore.CreateContainer(Definitions.Count, accepts: (index, definition, count) =>
            index >= 0 && index < Definitions.Count && count == 1 && Definitions[index].Accepts(definition.CategoryId));
        ItemContainer.PrepareChange = PrepareEquipmentChange;
        ItemContainer.ValidateState = ValidLayout;
        ItemContainer.PrepareTransfer = PrepareTransfer;
        ItemContainer.Subscribe(NotifyObservers);
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Equipment container created: slots={Definitions.Count}.");
    }

    private static void ValidateCategory(string categoryId)
    {
        if (categoryId is not ("weapon" or "hull")) GameplayDefinitions.Current.ItemCategories.GetById(categoryId);
    }

    private bool ValidLayout(ItemEntity?[] slots)
    {
        var upgraded = WeaponSlotPolicy.HasHeavyUpgrade(slots);
        string? module = null;
        var weapons = 0;
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i]?.ItemDefinition is HightechItemDefinition hightech)
            {
                if (module == hightech.Archetype) return false;
                module = hightech.Archetype;
            }
            if (slots[i]?.ItemDefinition is WeaponItemDefinition weapon &&
                (++weapons > WeaponSlotPolicy.MaxSlots || !WeaponSlotPolicy.Accepts(Definitions[i].Key, weapon.CategoryId, upgraded)))
                return false;
        }
        return ToolSlotPolicy.Used(slots) <= ToolSlotPolicy.Capacity(slots);
    }

    private Action PrepareEquipmentChange(ItemEntity?[] slots)
    {
        var consumables = EquippedConsumables;
        var remaining = ToolSlotPolicy.Capacity(slots) - ToolSlotPolicy.Used(slots);
        if (remaining < consumables.Count)
        {
            var retained = new string[remaining];
            for (var i = 0; i < remaining; i++) retained[i] = consumables[i];
            consumables = Array.AsReadOnly(retained);
        }
        var count = 0;
        var unchanged = true;
        for (var i = 0; i < slots.Length; i++)
        {
            if (!Definitions[i].IsWeaponSlot || slots[i] is not { } item) continue;
            if (!_weaponGroups.TryGetBinding(i, item.Id, out _)) unchanged = false;
            count++;
        }
        var groups = _weaponGroups;
        if (!unchanged || count != groups.Bindings.Count)
        {
            var bindings = new WeaponGroupBinding[count];
            var index = 0;
            for (var i = 0; i < slots.Length; i++)
            {
                if (!Definitions[i].IsWeaponSlot || slots[i] is not { } item) continue;
                bindings[index++] = _weaponGroups.TryGetBinding(i, item.Id, out var previous)
                    ? previous : new WeaponGroupBinding(i, item.Id, true, false);
            }
            if (count == 2 && bindings[0].Primary && bindings[1].Primary &&
                !WeaponGroupConfiguration.CanShare(slots, bindings[0], bindings[1]))
            {
                var added = _weaponGroups.TryGetBinding(bindings[1].Slot, bindings[1].Item, out _) ? 0 : 1;
                bindings[added] = bindings[added] with { Primary = false, Secondary = !bindings[1 - added].Secondary };
            }
            groups = count == 0 ? WeaponGroupConfiguration.Empty : new WeaponGroupConfiguration(bindings);
        }
        var installShipChange = PrepareShipChange?.Invoke(slots);
        var previousSlots = ItemContainer.Entities;
        for (var i = 0; i < previousSlots.Length; i++)
            if (previousSlots[i]?.WeaponRuntimeState is { IsReloading: true } state && previousSlots[i]?.Id != slots[i]?.Id &&
                state.Revision >= long.MaxValue - 1) throw new OverflowException("Cannot cancel outgoing reload.");
        return () =>
        {
            for (var i = 0; i < previousSlots.Length; i++)
                if (previousSlots[i]?.Id != slots[i]?.Id) previousSlots[i]?.WeaponRuntimeState?.CancelReload();
            _weaponGroups = groups;
            EquippedConsumables = consumables;
            installShipChange?.Invoke();
        };
    }

    internal Action PrepareWeaponGroupConfirmation(ItemEntity?[] slots, long revision, WeaponGroupConfiguration groups,
        IReadOnlyList<string> equippedConsumables)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ArgumentNullException.ThrowIfNull(equippedConsumables);
        if (slots.Length != Definitions.Count || revision < Revision || revision == long.MaxValue || !ValidLayout(slots) ||
            equippedConsumables.Count > ToolSlotPolicy.Capacity(slots) - ToolSlotPolicy.Used(slots))
            throw new ArgumentException("Invalid equipment configuration revision or layout.");
        var selections = new string[equippedConsumables.Count];
        var same = selections.Length == EquippedConsumables.Count;
        for (var i = 0; i < selections.Length; i++)
        {
            var id = equippedConsumables[i];
            if (string.IsNullOrEmpty(id) || !GameplayDefinitions.Current.Items.TryGetById(id, out var item) ||
                !ItemSystem.Hotbar.ItemHotbarPolicy.IsConsumable(item) || Array.IndexOf(selections, id, 0, i) >= 0)
                throw new ArgumentException("Invalid or duplicate consumable type.");
            selections[i] = id;
            same = same && id == EquippedConsumables[i];
        }
        var consumables = same ? EquippedConsumables : Array.AsReadOnly(selections);
        var bindingIndex = 0;
        for (var slot = 0; slot < slots.Length; slot++)
        {
            if (!Definitions[slot].IsWeaponSlot || slots[slot] is not { } item) continue;
            if (bindingIndex >= groups.Bindings.Count || groups.Bindings[bindingIndex].Slot != slot ||
                groups.Bindings[bindingIndex].Item != item.Id)
                throw new ArgumentException("Fire groups must match all equipped weapon bindings.");
            bindingIndex++;
        }
        if (bindingIndex != groups.Bindings.Count || revision == Revision && (!same || !_weaponGroups.SameAs(groups)))
            throw new ArgumentException("Conflicting equipment configuration.");
        if (groups.SharedGroups != 0 && !WeaponGroupConfiguration.CanShare(slots, groups.Bindings[0], groups.Bindings[1]))
            throw new ArgumentException("Only matching light or medium weapon archetypes can share a fire group.");
        return () =>
        {
            _weaponGroups = groups;
            EquippedConsumables = consumables;
        };
    }

    public TransferResult SetConsumable(string definitionId, bool equipped, long revision)
    {
        if (Availability != TransferResult.Success) return Availability;
        if (revision != Revision || revision == long.MaxValue) return TransferResult.StaleRevision;
        if (string.IsNullOrEmpty(definitionId) || !GameplayDefinitions.Current.Items.TryGetById(definitionId, out var item) ||
            !ItemSystem.Hotbar.ItemHotbarPolicy.IsConsumable(item)) return TransferResult.IncompatiblePlacement;
        var current = EquippedConsumables;
        var index = -1;
        for (var i = 0; i < current.Count; i++)
            if (current[i] == definitionId) { index = i; break; }
        if (equipped == (index >= 0)) return TransferResult.NoChange;
        if (equipped && EquipmentSnapshot.FreeToolSlots <= 0) return TransferResult.CapacityExceeded;
        var next = new string[current.Count + (equipped ? 1 : -1)];
        for (int i = 0, j = 0; i < current.Count; i++)
            if (i != index) next[j++] = current[i];
        if (equipped) next[^1] = definitionId;
        return ConfirmConfiguration(_weaponGroups, next) ? TransferResult.Success : TransferResult.IncompatiblePlacement;
    }

    public void ApplyWeaponGroupDefinition(string[] primarySlots, string[] secondarySlots)
    {
        var bindings = new WeaponGroupBinding[_weaponGroups.Bindings.Count];
        for (var i = 0; i < bindings.Length; i++)
        {
            var binding = _weaponGroups.Bindings[i];
            var key = Definitions[binding.Slot].Key;
            bindings[i] = binding with { Primary = Array.IndexOf(primarySlots, key) >= 0, Secondary = Array.IndexOf(secondarySlots, key) >= 0 };
        }
        var groups = new WeaponGroupConfiguration(bindings);
        if (_weaponGroups.SameAs(groups)) return;
        if (Availability != TransferResult.Success || Revision == long.MaxValue || !ConfirmConfiguration(groups, EquippedConsumables))
            throw new InvalidOperationException("Cannot apply fire group definition.");
    }

    private bool ConfirmConfiguration(WeaponGroupConfiguration groups, IReadOnlyList<string> consumables)
    {
        var slots = ItemContainer.Entities;
        var revision = Revision + 1;
        var install = PrepareWeaponGroupConfirmation(slots, revision, groups, consumables);
        return ItemStore.Confirm(new[] { new ItemContainerConfirmation(ItemContainer, slots, revision) }, install);
    }

    public TransferResult SetWeaponGroups(int slot, ItemEntityId identity, long revision, bool primary, bool secondary)
    {
        if (Availability != TransferResult.Success) return Availability;
        if (revision != Revision || revision == long.MaxValue) return TransferResult.StaleRevision;
        if (slot < 0 || slot >= Definitions.Count || !Definitions[slot].IsWeaponSlot) return TransferResult.InvalidLocation;
        if (ItemContainer.Entities[slot] is not { } item || item.Id != identity) return TransferResult.StaleEntity;
        if (!_weaponGroups.TryGetBinding(slot, identity, out var previous)) return TransferResult.StaleEntity;
        if (previous.Primary == primary && previous.Secondary == secondary) return TransferResult.NoChange;
        var proposed = previous with { Primary = primary, Secondary = secondary };
        if ((_weaponGroups.BlockedGroups(ItemContainer.Entities, slot) & proposed.Mask) != 0)
            return TransferResult.IncompatiblePlacement;
        var bindings = new WeaponGroupBinding[_weaponGroups.Bindings.Count];
        for (var i = 0; i < bindings.Length; i++)
        {
            var binding = _weaponGroups.Bindings[i];
            bindings[i] = binding.Slot == slot ? proposed : binding;
        }
        var result = ConfirmConfiguration(new WeaponGroupConfiguration(bindings), EquippedConsumables) ? TransferResult.Success : TransferResult.IncompatiblePlacement;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Fire group update: slot={slot}, item={identity}, revision={revision}, primary={primary}, secondary={secondary}, result={result}.");
        return result;
    }

    public int FindSlot(string key)
    {
        for (var index = 0; index < Definitions.Count; index++)
            if (Definitions[index].Key == key) return index;
        return -1;
    }

    public bool CanPlace(string key, string definitionId)
    {
        var index = FindSlot(key);
        return index >= 0 && Definitions[index].Accepts(GameplayDefinitions.Current.Items.GetById(definitionId).CategoryId);
    }

    private void PrepareTransfer(Dictionary<ItemContainer, ItemEntity?[]> changes, ItemContainer storage)
    {
        var slots = changes[ItemContainer];
        var capacity = ToolSlotPolicy.Capacity(slots);
        var used = ToolSlotPolicy.Used(slots);
        var shrinking = capacity < ToolSlotPolicy.Capacity(ItemContainer.Entities);
        if (!shrinking && used + EquippedConsumables.Count > capacity)
            throw new InvalidOperationException("Insufficient tool slots.");
        var downgrade = WeaponSlotPolicy.HasHeavyUpgrade(ItemContainer.Entities) && !WeaponSlotPolicy.HasHeavyUpgrade(slots);
        if (!downgrade && !shrinking) return;
        var inventory = changes[storage];
        for (var index = slots.Length - 1; index >= 0; index--)
        {
            if (slots[index] is not { } item) continue;
            var slot = Definitions[index];
            if (shrinking && used > capacity && slot.IsToolSlot) used--;
            else if (!downgrade || !slot.IsWeaponSlot || WeaponSlotPolicy.Accepts(slot.Key, item.ItemDefinition.CategoryId, false)) continue;
            if (ReferenceEquals(storage, ItemContainer) || storage.Disposed || storage.Revision == long.MaxValue)
                throw new InvalidOperationException("Cannot return equipment to inventory.");
            var destination = -1;
            for (var i = 0; i < inventory.Length; i++)
                if (inventory[i] == null && storage.Accepts(i, item.ItemDefinition, item.Count)) { destination = i; break; }
            if (destination < 0)
            {
                if (storage.GrowthChunk == 0 || inventory.Length > ItemContainer.MaxCapacity - storage.GrowthChunk)
                    throw new InvalidOperationException("Inventory cannot hold unequipped items.");
                destination = inventory.Length;
                Array.Resize(ref inventory, inventory.Length + storage.GrowthChunk);
                if (!storage.Accepts(destination, item.ItemDefinition, item.Count))
                    throw new InvalidOperationException("Inventory cannot accept unequipped items.");
                changes[storage] = inventory;
            }
            inventory[destination] = item;
            slots[index] = null;
        }
    }

    // Subscriber failures are programming errors: propagate them immediately.
    internal void NotifyObservers() => Changed?.Invoke(EquipmentSnapshot);

    public void Dispose()
    {
        if (_disposed) return;
        _ = EquipmentSnapshot;
        ItemStore.DestroyContainer(ItemContainer);
        ItemContainer.Unsubscribe(NotifyObservers);
        _disposed = true;
        PrepareShipChange = null;
        Changed = null;
    }
}
