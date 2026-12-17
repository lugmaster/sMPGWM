using sMPGWM.Scripts.GameplayDataSystem;
using System;
using System.Collections.Generic;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.ItemSystem;

/// <summary>Item identity, storage and movement. Commands run on the game thread.</summary>
public sealed partial class ItemStore
{
    private readonly Dictionary<ItemEntityId, ItemEntity> _items = new();
    private readonly Dictionary<ItemEntityId, ItemLocation> _locations = new();
    private readonly Dictionary<ItemContainerId, ItemContainer> _containers = new();
    internal bool Publishing { get; private set; }
    internal bool IsEmpty => _containers.Count == 0 && _items.Count == 0 && _locations.Count == 0;

    public ItemEntity GetItem(ItemEntityId id) => _items[id];
    public ItemLocation GetLocation(ItemEntityId id) => _locations[id];

    public ItemContainerState Capture(ItemContainer container)
    {
        if (!Owns(container) || container.Disposed) throw new InvalidOperationException("Storage is not owned by this store.");
        if (Publishing) throw new InvalidOperationException("Cannot capture storage during publication.");
        return new ItemContainerState(container.Id, container.Revision, container.GrowthChunk, container.Entities);
    }

    /// <summary>Installs supplied identities into unpublished, empty containers as one authoritative transaction.</summary>
    public void Restore(IReadOnlyList<ItemContainerRestoration> batch) => Restore(batch, null);

    // Domain state must be prepared and validated before this call; installation must not fail or publish.
    internal void Restore(IReadOnlyList<ItemContainerRestoration> batch, Action? installDomainState)
    {
        ArgumentNullException.ThrowIfNull(batch);
        if (Publishing) throw new InvalidOperationException("Cannot restore storage during publication.");
        if (batch.Count == 0) return;
        var changes = new Dictionary<ItemContainer, ItemEntity?[]>();
        var restoredIds = new HashSet<ulong>();
        var entries = new ItemContainerRestoration[batch.Count];
        ulong maximumId = 0;
        for (var i = 0; i < entries.Length; i++)
        {
            var entry = batch[i];
            var container = entry.Container;
            var state = entry.State;
            if (container == null || state == null || !Owns(container) || container.Disposed || container.Revision != 0)
                throw new ArgumentException("Restoration requires pristine containers owned by this store.", nameof(batch));
            foreach (var item in container.Entities)
                if (item != null) throw new ArgumentException("Restoration cannot replace existing items.", nameof(batch));
            if (state.Id.Value == 0 || state.Id.Value >= long.MaxValue || state.Revision < 0 ||
                state.GrowthChunk != container.GrowthChunk || !restoredIds.Add(state.Id.Value))
                throw new ArgumentException("Invalid or duplicate restored container identity, revision, or growth policy.", nameof(batch));
            maximumId = Math.Max(maximumId, state.Id.Value);
            var slots = new ItemEntity?[state.Slots.Count];
            for (var slot = 0; slot < slots.Length; slot++)
            {
                if (state.Slots[slot] is not { } item) continue;
                if (item.Id.Value == 0 || item.Id.Value >= long.MaxValue || !restoredIds.Add(item.Id.Value) ||
                    !GameplayDefinitions.Current.Items.TryGetById(item.DefinitionId, out var definition))
                    throw new ArgumentException("Invalid, duplicate, or unknown restored item identity/definition.", nameof(batch));
                if (!ItemEntity.TryCreate(item.Id, definition, item.Count, item.Quality, item.Upgrades, out slots[slot]))
                    throw new ArgumentException("Invalid restored item count, quality or modifiers.", nameof(batch));
                if (item.RuntimeSlots.Length != slots[slot]!.RuntimeSlots.Length ||
                    item.CooldownDeadlineTicks.Length != slots[slot]!.CooldownDeadlineTicks.Length)
                    throw new ArgumentException("Invalid ability state shape.", nameof(batch));
                foreach (var runtime in item.RuntimeSlots)
                {
                    if (runtime == null) continue;
                    if (!restoredIds.Add(runtime.Id.Value) ||
                        !GameplayDefinitions.Current.Items.TryGetById(runtime.DefinitionId, out var known) ||
                        !ReferenceEquals(known, runtime.ItemDefinition))
                        throw new ArgumentException("Invalid or duplicate installed runtime.", nameof(batch));
                    maximumId = Math.Max(maximumId, runtime.Id.Value);
                }
                slots[slot]!.CopyAbilitiesFrom(item);
                if ((item.WeaponRuntimeState == null) != (slots[slot]!.WeaponRuntimeState == null))
                    throw new ArgumentException("Restored weapon state does not match its definition.", nameof(batch));
                if (item.WeaponRuntimeState is { } weapon)
                    slots[slot]!.WeaponRuntimeState!.Restore(weapon.Revision, weapon.NextEligibleTick, weapon.Sequence, weapon.LastAcceptedTick,
                        weapon.Rounds, weapon.ReloadStartTick, weapon.ReloadDeadlineTick);
                if ((item.ToolRuntimeState == null) != (slots[slot]!.ToolRuntimeState == null))
                    throw new ArgumentException("Restored tool state does not match its definition.", nameof(batch));
                if (item.ToolRuntimeState is { } tool)
                    slots[slot]!.ToolRuntimeState!.Restore(tool.NextPulseTick, tool.Sequence);
                maximumId = Math.Max(maximumId, item.Id.Value);
            }
            if (!Valid(container, slots) || !changes.TryAdd(container, slots))
                throw new ArgumentException("Invalid restored placement, stack, capacity, or duplicate destination.", nameof(batch));
            entries[i] = entry;
        }
        foreach (var container in _containers.Values)
            if (!changes.ContainsKey(container) && restoredIds.Contains(container.Id.Value))
                throw new ArgumentException("Restored identity conflicts with retained storage.", nameof(batch));
        foreach (var item in _items.Values)
        {
            if (restoredIds.Contains(item.Id.Value))
                throw new ArgumentException("Restored identity conflicts with a retained item.", nameof(batch));
            foreach (var runtime in item.RuntimeSlots)
                if (runtime != null && restoredIds.Contains(runtime.Id.Value))
                    throw new ArgumentException("Restored identity conflicts with a retained runtime.", nameof(batch));
        }
        var transaction = Prepare(changes);
        RuntimeIds.ReserveThrough(maximumId);
        foreach (var entry in entries) _containers.Remove(entry.Container.Id);
        foreach (var entry in entries)
        {
            entry.Container.Id = entry.State.Id;
            _containers.Add(entry.Container.Id, entry.Container);
        }
        transaction.Commit();
        foreach (var entry in entries) entry.Container.Revision = entry.State.Revision;
        installDomainState?.Invoke();
        Publish(changes.Keys);
    }

    public void DestroyContainer(ItemContainer container)
    {
        if (!Owns(container)) return;
        if (Publishing) throw new InvalidOperationException("Cannot destroy storage during publication.");
        foreach (var item in container.Entities)
        {
            if (item == null) continue;
            _items.Remove(item.Id);
            _locations.Remove(item.Id);
        }
        _containers.Remove(container.Id);
        container.Destroy();
    }

    public ItemContainer CreateContainer(int capacity, int growthChunk = 0,
        Func<int, ItemDefinition, int, bool>? accepts = null)
    {
        if (Publishing) throw new InvalidOperationException("Cannot create storage during publication.");
        if (capacity < 0 || capacity > ItemContainer.MaxCapacity || growthChunk < 0 || growthChunk > ItemContainer.MaxCapacity)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        var container = new ItemContainer(capacity, growthChunk, accepts);
        _containers.Add(container.Id, container);
        return container;
    }

    /// <summary>Creates stacks directly at their initial location; no registered item exists without one.</summary>
    public InventoryResult CreateItems(ItemContainer destination, string definitionId, long quantity, string? qualityId = null)
    {
        // Multiplayer: send this command to the host; clients must not create authoritative items locally.
        if (!Owns(destination) || destination.Disposed) return InventoryResult.Disposed;
        if (Publishing) return InventoryResult.PublicationInProgress;
        if (quantity < 0) return InventoryResult.NegativeQuantity;
        if (quantity == 0) return InventoryResult.NoChange;
        if (!GameplayDefinitions.Current.Items.TryGetById(definitionId, out var definition)) return InventoryResult.UnknownDefinition;
        IngredientQualityDefinition? quality = null;
        if (qualityId != null && (definition is not IngredientItemDefinition ingredient ||
            !EquipmentUpgradeRules.Qualities(ingredient).TryGetById(qualityId, out quality))) return InventoryResult.UnknownDefinition;
        if (destination.Revision == long.MaxValue) return InventoryResult.CapacityExceeded;
        var remaining = quantity;
        foreach (var item in destination.Entities)
            if (item?.DefinitionId == definitionId) remaining -= Math.Min(remaining, definition.StackLimit - item.Count);
        var stacks = remaining / definition.StackLimit + (remaining % definition.StackLimit == 0 ? 0 : 1);
        var emptySlots = 0;
        foreach (var item in destination.Entities)
            if (item == null) emptySlots++;
        var extra = Math.Max(0, stacks - emptySlots);
        if (extra > 0 && destination.GrowthChunk == 0) return InventoryResult.CapacityExceeded;
        var chunks = extra == 0 ? 0 : (extra - 1) / destination.GrowthChunk + 1;
        if (chunks > (ItemContainer.MaxCapacity - destination.Capacity) / Math.Max(1, destination.GrowthChunk))
            return InventoryResult.CapacityExceeded;
        Dictionary<ItemContainer, ItemEntity?[]> changes;
        PreparedTransaction transaction;
        try
        {
            var slots = new ItemEntity?[checked(destination.Capacity + (int)chunks * destination.GrowthChunk)];
            Array.Copy(destination.Entities, slots, destination.Capacity);
            remaining = quantity;
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] is not { } item || item.DefinitionId != definitionId) continue;
                var added = (int)Math.Min(remaining, definition.StackLimit - item.Count);
                if (added == 0) continue;
                slots[index] = new ItemEntity(item.Id, definition, item.Count + added);
                remaining -= added;
            }
            for (var index = 0; index < slots.Length && remaining > 0; index++)
            {
                if (slots[index] is not null) continue;
                var count = (int)Math.Min(remaining, definition.StackLimit);
                slots[index] = new ItemEntity(ItemEntityId.Create(), definition, count, quality);
                remaining -= count;
            }
            if (!Valid(destination, slots)) return InventoryResult.CapacityExceeded;
            changes = new Dictionary<ItemContainer, ItemEntity?[]> { [destination] = slots };
            transaction = Prepare(changes);
        }
        catch (OutOfMemoryException) { return InventoryResult.CapacityExceeded; }
        catch (OverflowException) { return InventoryResult.CapacityExceeded; }
        catch (ArgumentException) { return InventoryResult.CapacityExceeded; }
        catch (InvalidOperationException) { return InventoryResult.CapacityExceeded; }
        transaction.Commit();
        Publish(changes.Keys);
        return InventoryResult.Success;
    }

    /// <summary>Moves as much of a stack as fits, committing both containers together.</summary>
    public int CollectItem(ItemEntityId id, ItemContainer destination)
    {
        if (Publishing || !Owns(destination) || destination.Disposed ||
            !_locations.TryGetValue(id, out var location)) return 0;
        var source = _containers[location.ContainerId];
        if (source == destination || source.Disposed || source.Revision == long.MaxValue || destination.Revision == long.MaxValue) return 0;
        var item = _items[id];
        var remaining = item.Count;
        var capacity = destination.Capacity;
        var room = 0L;
        for (var i = 0; i < capacity; i++)
        {
            var existing = destination.Entities[i];
            if (existing == null && destination.Accepts(i, item.ItemDefinition, remaining)) room += item.ItemDefinition.StackLimit;
            else if (existing?.DefinitionId == item.DefinitionId && destination.Accepts(i, item.ItemDefinition, existing.Count + Math.Min(remaining, item.ItemDefinition.StackLimit - existing.Count)))
                room += item.ItemDefinition.StackLimit - existing.Count;
        }
        while (room < remaining && destination.GrowthChunk > 0 && capacity <= ItemContainer.MaxCapacity - destination.GrowthChunk)
        {
            room += (long)destination.GrowthChunk * item.ItemDefinition.StackLimit;
            capacity += destination.GrowthChunk;
        }
        if (room == 0) return 0;
        Dictionary<ItemContainer, ItemEntity?[]> changes;
        PreparedTransaction transaction;
        try
        {
            var slots = new ItemEntity?[capacity];
            Array.Copy(destination.Entities, slots, destination.Capacity);
            for (var i = 0; i < slots.Length && remaining > 0; i++)
            {
                if (slots[i] is not { } existing || existing.DefinitionId != item.DefinitionId) continue;
                var moved = Math.Min(remaining, item.ItemDefinition.StackLimit - existing.Count);
                if (moved == 0 || !destination.Accepts(i, item.ItemDefinition, existing.Count + moved)) continue;
                slots[i] = new ItemEntity(existing.Id, item.ItemDefinition, existing.Count + moved);
                remaining -= moved;
            }
            for (var i = 0; i < slots.Length && remaining > 0; i++)
            {
                if (slots[i] != null || !destination.Accepts(i, item.ItemDefinition, remaining)) continue;
                slots[i] = ResizeItem(item, remaining);
                remaining = 0;
            }
            if (remaining == item.Count) return 0;
            var sourceSlots = (ItemEntity?[])source.Entities.Clone();
            sourceSlots[location.SlotIndex] = remaining == 0 ? null : new ItemEntity(id, item.ItemDefinition, remaining);
            changes = new Dictionary<ItemContainer, ItemEntity?[]> { [source] = sourceSlots, [destination] = slots };
            transaction = Prepare(changes);
        }
        catch (ArgumentException) { return 0; }
        catch (InvalidOperationException) { return 0; }
        catch (OverflowException) { return 0; }
        transaction.Commit();
        Publish(changes.Keys);
        return item.Count - remaining;
    }

    public TransferResult TransferItem(ItemEntityId itemId, ItemLocation expectedSource, ItemLocation destination,
        long sourceRevision, long destinationRevision, ItemEntityId? expectedDestination = null, bool commit = true, int? quantity = null,
        (ItemContainer Container, Action<IReadOnlyList<ItemEntity?>> Report)? preview = null)
    {
        // Multiplayer: request this transfer from the host and apply its confirmed result on clients.
        if (Publishing) return TransferResult.PublicationInProgress;
        if (!_containers.TryGetValue(expectedSource.ContainerId, out var sourceContainer) ||
            !_containers.TryGetValue(destination.ContainerId, out var targetContainer)) return TransferResult.InvalidLocation;
        if (sourceContainer.Disposed || targetContainer.Disposed) return TransferResult.Disposed;
        if (expectedSource.SlotIndex < 0 || expectedSource.SlotIndex >= sourceContainer.Capacity ||
            destination.SlotIndex < 0 || destination.SlotIndex >= targetContainer.Capacity) return TransferResult.InvalidLocation;
        if (sourceRevision != sourceContainer.Revision || destinationRevision != targetContainer.Revision)
            return TransferResult.StaleRevision;
        var target = targetContainer.Entities[destination.SlotIndex];
        if (!_locations.TryGetValue(itemId, out var actual) || actual != expectedSource || target?.Id != expectedDestination)
            return TransferResult.StaleEntity;
        if (expectedSource == destination) return TransferResult.NoChange;
        var source = _items[itemId];
        if (quantity is <= 0 || quantity > source.Count) return TransferResult.IncompatiblePlacement;
        var requested = quantity ?? source.Count;
        var split = requested < source.Count;
        if (split && target != null && target.DefinitionId != source.DefinitionId) return TransferResult.IncompatiblePlacement;
        ItemEntity? nextSource = target;
        var nextTarget = source;
        var sourceCount = target?.Count ?? 0;
        var targetCount = source.Count;
        if (split && target == null)
        {
            nextSource = source;
            sourceCount = source.Count - requested;
            targetCount = requested;
        }
        if (target is not null && target.DefinitionId == source.DefinitionId && source.ItemDefinition.CanStack)
        {
            var moved = Math.Min(requested, target.ItemDefinition.StackLimit - target.Count);
            if (quantity.HasValue && moved != requested) return TransferResult.CapacityExceeded;
            if (moved == 0) return TransferResult.NoChange;
            sourceCount = source.Count - moved;
            targetCount = target.Count + moved;
            nextSource = sourceCount == 0 ? null : source;
            nextTarget = target;
        }
        if (nextSource is not null && !sourceContainer.Accepts(expectedSource.SlotIndex, nextSource.ItemDefinition, sourceCount) ||
            !targetContainer.Accepts(destination.SlotIndex, nextTarget.ItemDefinition, targetCount)) return TransferResult.IncompatiblePlacement;
        if (sourceContainer.Revision == long.MaxValue || targetContainer.Revision == long.MaxValue)
            return TransferResult.CapacityExceeded;
        if (!commit && preview == null && sourceContainer.PrepareChange == null && targetContainer.PrepareChange == null &&
            sourceContainer.ValidateState == null && targetContainer.ValidateState == null &&
            sourceContainer.PrepareTransfer == null && targetContainer.PrepareTransfer == null)
            return TransferResult.Success;
        Dictionary<ItemContainer, ItemEntity?[]> changes;
        PreparedTransaction transaction;
        try
        {
            if (split && target == null) nextTarget = new ItemEntity(ItemEntityId.Create(), source.ItemDefinition, requested);
            if (nextSource is not null && nextSource.Count != sourceCount)
                nextSource = new ItemEntity(nextSource.Id, nextSource.ItemDefinition, sourceCount);
            if (nextTarget.Count != targetCount)
                nextTarget = new ItemEntity(nextTarget.Id, nextTarget.ItemDefinition, targetCount);
            var sourceSlots = (ItemEntity?[])sourceContainer.Entities.Clone();
            var targetSlots = ReferenceEquals(sourceContainer, targetContainer) ? sourceSlots : (ItemEntity?[])targetContainer.Entities.Clone();
            sourceSlots[expectedSource.SlotIndex] = nextSource;
            targetSlots[destination.SlotIndex] = nextTarget;
            changes = new Dictionary<ItemContainer, ItemEntity?[]> { [sourceContainer] = sourceSlots, [targetContainer] = targetSlots };
            sourceContainer.PrepareTransfer?.Invoke(changes, targetContainer);
            if (!ReferenceEquals(sourceContainer, targetContainer)) targetContainer.PrepareTransfer?.Invoke(changes, sourceContainer);
            transaction = Prepare(changes);
        }
        catch (OutOfMemoryException) { return TransferResult.CapacityExceeded; }
        catch (OverflowException) { return TransferResult.CapacityExceeded; }
        catch (ArgumentException) { return TransferResult.IncompatiblePlacement; }
        catch (InvalidOperationException) { return TransferResult.IncompatiblePlacement; }
        if (!commit)
        {
            if (preview is { } view && changes.TryGetValue(view.Container, out var slots)) view.Report(slots);
            return TransferResult.Success;
        }
        transaction.Commit();
        Publish(changes.Keys);
        return TransferResult.Success;
    }

    internal bool UseOne(ItemContainer container, ItemEntityId id, Func<Action, bool> activate)
    {
        if (Publishing || !Owns(container) || container.Disposed || container.Revision == long.MaxValue ||
            !_locations.TryGetValue(id, out var location) || location.ContainerId != container.Id) return false;
        var item = container.Entities[location.SlotIndex]!;
        if (!Hotbar.ItemHotbarPolicy.IsConsumable(item.ItemDefinition)) return false;
        var slots = (ItemEntity?[])container.Entities.Clone();
        slots[location.SlotIndex] = item.Count == 1 ? null : new ItemEntity(item.Id, item.ItemDefinition, item.Count - 1);
        var changes = new Dictionary<ItemContainer, ItemEntity?[]> { [container] = slots };
        var transaction = Prepare(changes);
        var committed = false;
        Publishing = true;
        try
        {
            return activate(() =>
            {
                if (committed) throw new InvalidOperationException("Consumption is already committed.");
                transaction.Commit();
                committed = true;
            });
        }
        finally
        {
            Publishing = false;
            if (committed) Publish(changes.Keys);
        }
    }

    private bool Owns(ItemContainer container) => _containers.TryGetValue(container.Id, out var registered) && ReferenceEquals(container, registered);

    internal bool Confirm(ItemContainer inventory, ItemEntity?[] inventorySlots, long inventoryRevision,
        ItemContainer equipment, ItemEntity?[] equipmentSlots, long equipmentRevision) =>
        Confirm(new[] { new ItemContainerConfirmation(inventory, inventorySlots, inventoryRevision),
            new ItemContainerConfirmation(equipment, equipmentSlots, equipmentRevision) });

    internal bool Confirm(IReadOnlyList<ItemContainerConfirmation> batch) => Confirm(batch, null);

    // Domain state must be prepared and validated before this call; installation must not fail or publish.
    internal bool Confirm(IReadOnlyList<ItemContainerConfirmation> batch, Action? installDomainState)
    {
        if (Publishing || batch.Count == 0 || batch.Count > 32) return false;
        var changes = new Dictionary<ItemContainer, ItemEntity?[]>();
        Dictionary<ItemEntityId, ItemEntity>? installed = null;
        foreach (var entry in batch)
        {
            var container = entry.Container;
            if (!Owns(container) || container.Disposed || entry.Revision < container.Revision ||
                entry.Revision < 0 || !Valid(container, entry.Slots) || !changes.TryAdd(container, entry.Slots)) return false;
            if (entry.Revision == container.Revision && !SameItems(container.Entities, entry.Slots)) return false;
            foreach (var previous in container.Entities)
            {
                if (previous == null) continue;
                foreach (var runtime in previous.RuntimeSlots)
                    if (runtime != null) (installed ??= new()).Add(runtime.Id, runtime);
            }
        }
        foreach (var entry in batch)
        {
            foreach (var incoming in entry.Slots)
            {
                if (incoming == null) continue;
                if (!TryMergeDeadlines(incoming, installed)) return false;
                foreach (var runtime in incoming.RuntimeSlots)
                    if (runtime != null && !TryMergeDeadlines(runtime, installed)) return false;
                if (incoming.ToolRuntimeState is { } nextTool && _items.TryGetValue(incoming.Id, out var knownTool) &&
                    knownTool.ToolRuntimeState is { } currentTool)
                {
                    if (incoming.DefinitionId != knownTool.DefinitionId ||
                        nextTool.Sequence == currentTool.Sequence && nextTool.NextPulseTick != currentTool.NextPulseTick ||
                        nextTool.Sequence > currentTool.Sequence && nextTool.NextPulseTick <= currentTool.NextPulseTick) return false;
                    if (nextTool.Sequence <= currentTool.Sequence) incoming.ToolRuntimeState = currentTool;
                }
                if (incoming.WeaponRuntimeState is not { } next || !_items.TryGetValue(incoming.Id, out var known) || known.WeaponRuntimeState is not { } current) continue;
                if (incoming.DefinitionId != known.DefinitionId) return false;
                if (next.Revision <= current.Revision)
                {
                    if (!incoming.SameUpgrades(known) || next.Revision == current.Revision && !next.SameAs(current)) return false;
                    incoming.WeaponRuntimeState = current;
                }
                else if (next.Sequence < current.Sequence || next.LastAcceptedTick < current.LastAcceptedTick ||
                         next.NextEligibleTick < current.NextEligibleTick) return false;
            }
        }
        PreparedTransaction transaction;
        try { transaction = Prepare(changes, external: true); }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        catch (OverflowException) { return false; }
        transaction.Commit();
        foreach (var entry in batch) entry.Container.Revision = entry.Revision;
        installDomainState?.Invoke();
        Publish(changes.Keys);
        return true;
    }

    private bool TryMergeDeadlines(ItemEntity incoming, Dictionary<ItemEntityId, ItemEntity>? installed)
    {
        if (!_items.TryGetValue(incoming.Id, out var previous) &&
            (installed == null || !installed.TryGetValue(incoming.Id, out previous))) return true;
        if (previous.DefinitionId != incoming.DefinitionId ||
            previous.CooldownDeadlineTicks.Length != incoming.CooldownDeadlineTicks.Length) return false;
        for (var index = 0; index < incoming.CooldownDeadlineTicks.Length; index++)
            incoming.CooldownDeadlineTicks[index] = Math.Max(incoming.CooldownDeadlineTicks[index], previous.CooldownDeadlineTicks[index]);
        return true;
    }

    private static bool SameItems(ItemEntity?[] left, ItemEntity?[] right)
    {
        if (left.Length != right.Length) return false;
        for (var i = 0; i < left.Length; i++)
        {
            var a = left[i];
            var b = right[i];
            if (a?.Id != b?.Id || a?.DefinitionId != b?.DefinitionId || a?.Count != b?.Count ||
                a?.Quality != b?.Quality || a != null && (!a.SameUpgrades(b!) || !a.SameRuntimes(b!))) return false;
        }
        return true;
    }

    internal ItemContainer[] ReplaceWorldContainers(IReadOnlyList<ItemContainer> previous, IReadOnlyList<ItemContainerState> incoming)
    {
        if (Publishing) throw new InvalidOperationException("Cannot replace storage during publication.");
        var owned = new Dictionary<ItemContainerId, ItemContainer>();
        var changes = new Dictionary<ItemContainer, ItemEntity?[]>();
        foreach (var container in previous)
        {
            if (!Owns(container) || container.Disposed) throw new ArgumentException("Invalid world storage.");
            owned.Add(container.Id, container);
            changes.Add(container, new ItemEntity?[container.Capacity]);
        }
        var result = new ItemContainer[incoming.Count];
        var identities = new HashSet<ulong>();
        ulong maximum = 0;
        for (var i = 0; i < incoming.Count; i++)
        {
            var state = incoming[i];
            if (state.Id.Value == 0 || state.Id.Value >= long.MaxValue || !identities.Add(state.Id.Value) || state.Revision < 1 || state.GrowthChunk != 0 || state.Slots.Count != 1)
                throw new ArgumentException("Invalid world container snapshot.");
            if (!owned.TryGetValue(state.Id, out var container))
            {
                if (_containers.ContainsKey(state.Id) || _items.ContainsKey(ItemEntityId.FromNetwork(checked((long)state.Id.Value)))) throw new ArgumentException("Identity already owned.");
                container = new ItemContainer(1, 0, null) { Id = state.Id };
            }
            else if (state.Revision < container.Revision) throw new ArgumentException("Stale world container snapshot.");
            var slots = new ItemEntity?[1];
            var item = state.Slots[0] ?? throw new ArgumentException("Empty world drop.");
            if (item.Id.Value == 0 || item.Id.Value >= long.MaxValue || !identities.Add(item.Id.Value))
                throw new ArgumentException("Invalid world item identity.");
            foreach (var runtime in item.RuntimeSlots)
            {
                if (runtime == null) continue;
                if (!identities.Add(runtime.Id.Value)) throw new ArgumentException("Duplicate world runtime.");
                maximum = Math.Max(maximum, runtime.Id.Value);
            }
            slots[0] = item.Copy();
            if (owned.ContainsKey(state.Id) && state.Revision == container.Revision && !SameItems(container.Entities, slots))
                throw new ArgumentException("Conflicting world container revision.");
            changes[container] = slots;
            result[i] = container;
            maximum = Math.Max(maximum, Math.Max(state.Id.Value, item.Id.Value));
        }
        var transaction = Prepare(changes, external: true);
        _containers.EnsureCapacity(_containers.Count + incoming.Count);
        RuntimeIds.ReserveThrough(maximum);
        for (var i = 0; i < result.Length; i++) _containers.TryAdd(result[i].Id, result[i]);
        transaction.Commit();
        for (var i = 0; i < result.Length; i++) result[i].Revision = incoming[i].Revision;
        foreach (var container in previous)
            if (container.Slots[0] == null) { _containers.Remove(container.Id); container.Destroy(); }
        return result;
    }

    public void EvictReplica(ItemContainer container)
    {
        if (!Owns(container) || container.Disposed) return;
        if (Publishing) throw new InvalidOperationException("Cannot evict a replica during publication.");
        var changes = new Dictionary<ItemContainer, ItemEntity?[]> { [container] = new ItemEntity?[container.Capacity] };
        Prepare(changes).Commit();
        container.Revision = 0;
        Publish(changes.Keys);
    }

    private static bool Valid(ItemContainer container, ItemEntity?[] slots)
    {
        if (slots.Length > ItemContainer.MaxCapacity || container.GrowthChunk == 0 && slots.Length != container.Capacity) return false;
        for (var index = 0; index < slots.Length; index++)
            if (slots[index] is { } item && (item.Id == default || item.Count <= 0 ||
                item.Count > item.ItemDefinition.StackLimit || !container.Accepts(index, item.ItemDefinition, item.Count))) return false;
        return container.ValidateState?.Invoke(slots) ?? true;
    }

    private static void ValidateDeadlines(ItemEntity item)
    {
        foreach (var deadline in item.CooldownDeadlineTicks)
            if (deadline is < 0 or > NetworkSystem.SnapshotEnvelope.MaxTick)
                throw new ArgumentException("Invalid item ability cooldown deadline.");
    }

    private PreparedTransaction Prepare(Dictionary<ItemContainer, ItemEntity?[]> changes, bool external = false)
    {
        var identities = new HashSet<ItemEntityId>();
        var finalCount = _items.Count;
        foreach (var (container, slots) in changes)
        {
            if (!Valid(container, slots)) throw new ArgumentException("Invalid resulting container state.");
            foreach (var item in container.Entities)
                if (item != null) finalCount--;
            foreach (var item in slots)
            {
                if (item == null) continue;
                if (!identities.Add(item.Id) || _locations.TryGetValue(item.Id, out var location) &&
                    !changes.ContainsKey(_containers[location.ContainerId]))
                    throw new ArgumentException("Duplicate item identity across containers.");
                for (var slot = 0; slot < item.RuntimeSlots.Length; slot++)
                {
                    if (item.RuntimeSlots[slot] is not { } runtime) continue;
                    if (runtime.Id.Value is 0 or >= long.MaxValue || runtime.Count != 1 ||
                        !item.CanInstall(slot, runtime.ItemDefinition) || !identities.Add(runtime.Id) ||
                        _locations.TryGetValue(runtime.Id, out var existing) && !changes.ContainsKey(_containers[existing.ContainerId]))
                        throw new ArgumentException("Invalid installed runtime or duplicate identity.");
                    ValidateDeadlines(runtime);
                }
                ValidateDeadlines(item);
                finalCount = checked(finalCount + 1);
            }
        }
        if (external)
        {
            foreach (var existing in _items.Values)
            {
                if (existing.RuntimeSlots.Length == 0 || changes.ContainsKey(_containers[_locations[existing.Id].ContainerId])) continue;
                foreach (var runtime in existing.RuntimeSlots)
                    if (runtime != null && identities.Contains(runtime.Id))
                        throw new ArgumentException("Runtime already installed in retained equipment.");
            }
        }
        var states = new ItemContainer.PreparedState[changes.Count];
        var domainInstalls = new Action?[changes.Count];
        var index = 0;
        foreach (var (container, slots) in changes)
        {
            states[index] = container.Prepare(slots);
            domainInstalls[index] = container.PrepareChange?.Invoke(slots);
            index++;
        }
        // Reserve before committing so index updates cannot allocate midway through a transfer.
        _items.EnsureCapacity(finalCount);
        _locations.EnsureCapacity(finalCount);
        return new PreparedTransaction(this, states, domainInstalls);
    }

    private sealed class PreparedTransaction(ItemStore store, ItemContainer.PreparedState[] states, Action?[] domainInstalls)
    {
        internal void Commit()
        {
            foreach (var state in states)
                foreach (var item in state.Container.Entities)
                    if (item != null) { store._items.Remove(item.Id); store._locations.Remove(item.Id); }
            foreach (var state in states)
            {
                state.Install();
                var entities = state.Container.Entities;
                for (var index = 0; index < entities.Length; index++)
                {
                    if (entities[index] is not { } item) continue;
                    store._items.Add(item.Id, item);
                    store._locations.Add(item.Id, new ItemLocation(state.Container.Id, index));
                }
            }
            foreach (var install in domainInstalls) install?.Invoke();
        }
    }

    private void Publish(IEnumerable<ItemContainer> containers)
    {
        // Publication is outside command error handling: even overflow/OOM in a subscriber must escape.
        Publishing = true;
        try
        {
            foreach (var container in containers) container.PublishDomainChange?.Invoke();
            foreach (var container in containers) container.Publish();
        }
        finally { Publishing = false; }
    }
}
