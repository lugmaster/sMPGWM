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

    public IReadOnlyList<EquipmentSlotDefinition> Definitions { get; }
    public ItemStore ItemStore { get; }
    public ItemContainer ItemContainer { get; }
    private EquipmentSnapshot? _snapshot;
    private ItemEntity?[]? _snapshotEntities;
    public EquipmentSnapshot EquipmentSnapshot => _snapshot is { } snapshot && snapshot.Revision == ItemContainer.Revision && ReferenceEquals(snapshot.WeaponGroupConfiguration, _weaponGroups) &&
        (_disposed || ReferenceEquals(_snapshotEntities, ItemContainer.Entities))
        ? snapshot : _snapshot = new EquipmentSnapshot(ItemContainer.Revision, _snapshotEntities = ItemContainer.Entities, _weaponGroups);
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
            for (var i = 0; i < definitions.Count; i++)
                if (definitions[i].AcceptedCategory is not ("weapon" or "tool")) GameplayDefinitions.Current.ItemCategories.GetById(definitions[i].AcceptedCategory);
            Definitions = definitions;
        }
        else
        {
            var copy = new EquipmentSlotDefinition[definitions.Count];
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var singletonCategories = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < copy.Length; i++)
            {
                var definition = definitions[i];
                if (definition == null || string.IsNullOrWhiteSpace(definition.Key) || definition.Key.Length > 64 || !keys.Add(definition.Key))
                    throw new ArgumentException("Invalid or duplicate equipment slot key.", nameof(definitions));
                if (definition.AcceptedCategory is not ("weapon" or "tool")) GameplayDefinitions.Current.ItemCategories.GetById(definition.AcceptedCategory);
                if (definition.AcceptedCategory is "engine" or "hull" or "shield_generator" or "reactor" or "battery" or "weapon_fixture" or "tool_fixture" or "radar_scanner" &&
                    !singletonCategories.Add(definition.AcceptedCategory))
                    throw new ArgumentException("Duplicate singleton component category.", nameof(definitions));
                copy[i] = definition;
            }
            Definitions = Array.AsReadOnly(copy);
        }
        ItemContainer = itemStore.CreateContainer(Definitions.Count, accepts: (index, definition, count) =>
            index >= 0 && index < Definitions.Count && count == 1 && Definitions[index].Accepts(definition.CategoryId));
        ItemContainer.PrepareChange = PrepareEquipmentChange;
        ItemContainer.ValidateState = slots => WeaponSlotPolicy.Used(slots) <= WeaponSlotPolicy.Capacity(slots) &&
            ToolSlotPolicy.Used(slots) <= ToolSlotPolicy.Capacity(slots);
        ItemContainer.PrepareTransfer = PrepareTransfer;
        ItemContainer.Subscribe(NotifyObservers);
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Equipment container created: slots={Definitions.Count}.");
    }

    private Action PrepareEquipmentChange(ItemEntity?[] slots)
    {
        var count = 0;
        var unchanged = true;
        for (var i = 0; i < slots.Length; i++)
        {
            if (!Definitions[i].IsFixtureSlot || slots[i] is not { } item) continue;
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
                if (!Definitions[i].IsFixtureSlot || slots[i] is not { } item) continue;
                bindings[index++] = _weaponGroups.TryGetBinding(i, item.Id, out var previous)
                    ? previous : new WeaponGroupBinding(i, item.Id, true, false);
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
            installShipChange?.Invoke();
        };
    }

    internal Action PrepareWeaponGroupConfirmation(ItemEntity?[] slots, long revision, WeaponGroupConfiguration groups)
    {
        ArgumentNullException.ThrowIfNull(groups);
        if (slots.Length != Definitions.Count || revision < Revision || revision == long.MaxValue)
            throw new ArgumentException("Invalid equipment configuration revision or layout.");
        var bindingIndex = 0;
        for (var slot = 0; slot < slots.Length; slot++)
        {
            if (!Definitions[slot].IsFixtureSlot || slots[slot] is not { } item) continue;
            if (bindingIndex >= groups.Bindings.Count || groups.Bindings[bindingIndex].Slot != slot ||
                groups.Bindings[bindingIndex].Item != item.Id)
                throw new ArgumentException("Fire groups must match all equipped weapon and tool bindings.");
            bindingIndex++;
        }
        if (bindingIndex != groups.Bindings.Count || revision == Revision && !_weaponGroups.SameAs(groups))
            throw new ArgumentException("Conflicting fixture configuration.");
        return () => _weaponGroups = groups;
    }

    public void ApplyWeaponGroupDefinition(string[] primarySlots, string[] secondarySlots)
        => ApplyFixtureGroups(primarySlots, secondarySlots, false);

    public void ApplyToolGroupDefinition(string[] primarySlots, string[] secondarySlots)
        => ApplyFixtureGroups(primarySlots, secondarySlots, true);

    private void ApplyFixtureGroups(string[] primarySlots, string[] secondarySlots, bool tools)
    {
        var bindings = new WeaponGroupBinding[_weaponGroups.Bindings.Count];
        for (var i = 0; i < bindings.Length; i++)
        {
            var binding = _weaponGroups.Bindings[i];
            if (Definitions[binding.Slot].IsToolSlot != tools)
            {
                bindings[i] = binding;
                continue;
            }
            var key = Definitions[binding.Slot].Key;
            bindings[i] = binding with { Primary = Array.IndexOf(primarySlots, key) >= 0, Secondary = Array.IndexOf(secondarySlots, key) >= 0 };
        }
        var groups = new WeaponGroupConfiguration(bindings);
        if (_weaponGroups.SameAs(groups)) return;
        if (Availability != TransferResult.Success || Revision == long.MaxValue || !ConfirmGroups(groups))
            throw new InvalidOperationException("Cannot apply fire group definition.");
    }

    private bool ConfirmGroups(WeaponGroupConfiguration groups)
    {
        var slots = ItemContainer.Entities;
        var revision = Revision + 1;
        var install = PrepareWeaponGroupConfirmation(slots, revision, groups);
        return ItemStore.Confirm(new[] { new ItemContainerConfirmation(ItemContainer, slots, revision) }, install);
    }

    public TransferResult SetWeaponGroups(int slot, ItemEntityId identity, long revision, bool primary, bool secondary)
    {
        if (Availability != TransferResult.Success) return Availability;
        if (revision != Revision || revision == long.MaxValue) return TransferResult.StaleRevision;
        if (slot < 0 || slot >= Definitions.Count || !Definitions[slot].IsFixtureSlot) return TransferResult.InvalidLocation;
        if (ItemContainer.Entities[slot] is not { } item || item.Id != identity) return TransferResult.StaleEntity;
        if (!_weaponGroups.TryGetBinding(slot, identity, out var previous)) return TransferResult.StaleEntity;
        if (previous.Primary == primary && previous.Secondary == secondary) return TransferResult.NoChange;
        var bindings = new WeaponGroupBinding[_weaponGroups.Bindings.Count];
        for (var i = 0; i < bindings.Length; i++)
        {
            var binding = _weaponGroups.Bindings[i];
            bindings[i] = binding.Slot == slot ? binding with { Primary = primary, Secondary = secondary } : binding;
        }
        var result = ConfirmGroups(new WeaponGroupConfiguration(bindings)) ? TransferResult.Success : TransferResult.IncompatiblePlacement;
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
        ReturnExcess(changes, storage, false);
        ReturnExcess(changes, storage, true);
    }

    private void ReturnExcess(Dictionary<ItemContainer, ItemEntity?[]> changes, ItemContainer storage, bool tools)
    {
        var slots = changes[ItemContainer];
        var capacity = tools ? ToolSlotPolicy.Capacity(slots) : WeaponSlotPolicy.Capacity(slots);
        var previousCapacity = tools ? ToolSlotPolicy.Capacity(ItemContainer.Entities) : WeaponSlotPolicy.Capacity(ItemContainer.Entities);
        if (capacity >= previousCapacity) return;
        var used = tools ? ToolSlotPolicy.Used(slots) : WeaponSlotPolicy.Used(slots);
        if (used <= capacity) return;
        if (ReferenceEquals(storage, ItemContainer) || storage.Disposed || storage.Revision == long.MaxValue)
            throw new InvalidOperationException("Cannot return fixture equipment to inventory.");
        var inventory = changes[storage];
        for (var index = slots.Length - 1; index >= 0 && used > capacity; index--)
        {
            if (slots[index] is not { } item || !(tools ? Definitions[index].IsToolSlot : Definitions[index].IsWeaponSlot)) continue;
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
            used -= tools ? ToolSlotPolicy.GetCost(item.ItemDefinition) : WeaponSlotPolicy.GetCost(item.ItemDefinition.CategoryId);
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
