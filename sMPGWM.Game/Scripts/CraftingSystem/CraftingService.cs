using System;
using System.Collections.Generic;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.CraftingSystem;

public sealed class CraftingService(ItemStore store)
{
    public const int TicksPerSecond = SimulationTiming.StepsPerSecond;
    public const int MaxQueuedExecutions = 4096;
    public const int MaxCompletionsPerAdvance = 32;
    private CraftingQueueState? _nextActive;
    private int _activeCount;
    private long _currentTick = -1;
    private readonly Dictionary<(long Station, long Account), CraftingQueueState> _queues = new();
    private readonly List<(long Station, long Account)> _removed = new();
    public Exception? LastPublicationError { get; private set; }
    public event Action<CraftingQueueState>? Changed;

    // TEST-SUPPORT: CRAFTING-INSTALL-FAILURE-1
    // Tests: sMPGWM.Tests.CraftingSystem.CraftingServiceTests
    internal Action<int>? InstallationStage { get; set; }

    public CraftingQueueState GetOrCreate(long stationId, CurrencyAccount account)
    {
        if (_queues.TryGetValue((stationId, account.RuntimeId), out var existing))
        {
            if (!ReferenceEquals(account, existing.Account)) throw new ArgumentException("Crafting account identity changed.");
            return existing;
        }
        if (stationId <= 0 || store.Publishing) throw new InvalidOperationException("Cannot create a crafting queue now.");
        var state = new CraftingQueueState(store, stationId, account);
        _queues.Add((stationId, account.RuntimeId), state);
        return state;
    }

    public bool TryGet(long stationId, long accountId, out CraftingQueueState state) =>
        _queues.TryGetValue((stationId, accountId), out state!);

    public CraftingResult Enqueue(CraftingQueueState state, ItemContainer cargo, CraftingRecipeDefinition recipe,
        int amount, long tick, Action? committed = null)
    {
        if (store.Publishing) return CraftingResult.Busy;
        LastPublicationError = null;
        if (!Owns(state) || cargo.Disposed || ReferenceEquals(cargo, state.Reserved) ||
            ReferenceEquals(cargo, state.Collection.ItemContainer)) return CraftingResult.InvalidState;
        if (IsCatchingUp(state)) return CraftingResult.Busy;
        if (amount <= 0 || amount > MaxQueuedExecutions - state.TotalExecutions || tick < 0)
            return CraftingResult.InvalidQuantity;
        if (state.Revision >= long.MaxValue - 1 || state.Account.Revision >= long.MaxValue - 1) return CraftingResult.Overflow;
        ItemStore.PreparedItemChange? items;
        CraftingQueueState.Batch batch;
        long balance, fee, duration, outputSlots, queuedDuration, deadline;
        try
        {
            fee = checked(recipe.CraftingFee * amount);
            if (state.Account.Balance < fee) return CraftingResult.InsufficientFunds;
            balance = checked(state.Account.Balance - fee);
            foreach (var component in recipe.RequiredComponents)
            {
                var required = checked(component.Quantity * amount);
                foreach (var item in cargo.Entities)
                    if (item?.DefinitionId == component.ItemId) required -= Math.Min(required, item.Count);
                if (required != 0) return CraftingResult.InsufficientComponents;
            }
            duration = checked((long)Math.Ceiling(recipe.ProductionTime * TicksPerSecond));
            if (duration <= 0 || recipe.CraftingFee < 0) return CraftingResult.InvalidState;
            var definition = GameplayDefinitions.Current.Items.GetById(recipe.Output.ItemId);
            outputSlots = recipe.Output.Quantity / definition.StackLimit + (recipe.Output.Quantity % definition.StackLimit == 0 ? 0 : 1);
            var totalOutputSlots = checked(state.OutputSlotBudget + outputSlots * amount);
            if (totalOutputSlots > ItemContainer.MaxCapacity) return CraftingResult.CapacityExceeded;
            queuedDuration = checked(state.QueuedDurationTicks + duration * amount);
            _ = checked(tick + queuedDuration);
            deadline = state.TotalExecutions == 0 ? checked(tick + duration) : state.ActiveDeadlineTick;
            if (!store.TryPrepareCraftingReservation(cargo, state.Reserved, recipe.RequiredComponents, amount,
                    state.Collection.ItemContainer, totalOutputSlots, out items)) return CraftingResult.CapacityExceeded;
            batch = new CraftingQueueState.Batch(recipe, amount, duration, outputSlots);
            state.Batches.EnsureCapacity(state.Batches.Count + 1);
        }
        catch (OverflowException) { return CraftingResult.Overflow; }
        catch (OutOfMemoryException) { return CraftingResult.CapacityExceeded; }
        catch (ArgumentException) { return CraftingResult.InvalidState; }
        catch (InvalidOperationException) { return CraftingResult.InvalidState; }
        var accountChange = new PreparedAccountChange(state.Account, balance);
        if (!EconomyTransaction.TryBegin(store, out var transaction)) return CraftingResult.Busy;
        try
        {
            if (!transaction.TryInstall(items, accountChange, installationStage: InstallationStage))
                return CraftingResult.InstallationFailed;
            if (state.TotalExecutions == 0) Activate(state);
            state.Batches.Add(batch);
            state.TotalExecutions += amount;
            state.OutputSlotBudget += outputSlots * amount;
            state.QueuedDurationTicks = queuedDuration;
            state.ActiveDeadlineTick = deadline;
            state.Revision++;
            transaction.Notify(committed);
            transaction.Notify(static value => value.Publish(), cargo);
            transaction.Notify(static value => value.Publish(), state.Account);
            Publish(ref transaction, state);
            return CraftingResult.Success;
        }
        finally { LastPublicationError ??= transaction.PublicationError; transaction.Dispose(); }
    }

    public CraftingResult CancelPending(CraftingQueueState state, ItemContainer cargo, Action? committed = null)
    {
        if (store.Publishing) return CraftingResult.Busy;
        LastPublicationError = null;
        if (!Owns(state) || cargo.Disposed || ReferenceEquals(cargo, state.Collection.ItemContainer)) return CraftingResult.InvalidState;
        if (IsCatchingUp(state)) return CraftingResult.Busy;
        if (state.TotalExecutions <= 1) return CraftingResult.NothingToCancel;
        if (state.Revision >= long.MaxValue - 1 || state.Account.Revision >= long.MaxValue - 1) return CraftingResult.Overflow;
        var active = state.Batches[0];
        ItemStore.PreparedItemChange? items;
        long balance;
        try
        {
            long refund = 0;
            for (var index = 0; index < state.Batches.Count; index++)
            {
                var batch = state.Batches[index];
                refund = checked(refund + batch.Recipe.CraftingFee * (batch.Remaining - (index == 0 ? 1 : 0)));
            }
            balance = checked(state.Account.Balance + refund);
            if (!store.TryPrepareCraftingCancellation(state.Reserved, cargo, state.Collection.ItemContainer,
                    active.Recipe, out items)) return CraftingResult.CapacityExceeded;
        }
        catch (OverflowException) { return CraftingResult.Overflow; }
        catch (OutOfMemoryException) { return CraftingResult.CapacityExceeded; }
        catch (ArgumentException) { return CraftingResult.InvalidState; }
        catch (InvalidOperationException) { return CraftingResult.InvalidState; }
        var accountChange = new PreparedAccountChange(state.Account, balance);
        if (!EconomyTransaction.TryBegin(store, out var transaction)) return CraftingResult.Busy;
        try
        {
            if (!transaction.TryInstall(items, accountChange, installationStage: InstallationStage))
                return CraftingResult.InstallationFailed;
            active.Remaining = 1;
            state.Batches.RemoveRange(1, state.Batches.Count - 1);
            state.TotalExecutions = 1;
            state.OutputSlotBudget = active.OutputSlots;
            state.QueuedDurationTicks = active.DurationTicks;
            state.Revision++;
            transaction.Notify(committed);
            transaction.Notify(static value => value.Publish(), cargo);
            transaction.Notify(static value => value.Publish(), state.Collection.ItemContainer);
            transaction.Notify(static value => value.Publish(), state.Account);
            Publish(ref transaction, state);
            return CraftingResult.Success;
        }
        finally { LastPublicationError ??= transaction.PublicationError; transaction.Dispose(); }
    }

    public CraftingResult Pickup(CraftingQueueState state, ItemContainer cargo, ItemEntityId source,
        int quantity, int destinationSlot = -1, Action? committed = null)
    {
        if (store.Publishing) return CraftingResult.Busy;
        LastPublicationError = null;
        if (!Owns(state) || cargo.Disposed || ReferenceEquals(cargo, state.Collection.ItemContainer)) return CraftingResult.InvalidState;
        if (quantity <= 0) return CraftingResult.InvalidQuantity;
        if (state.Revision >= long.MaxValue - 1) return CraftingResult.Overflow;
        var found = false;
        foreach (var item in state.Collection.ItemContainer.Entities)
            if (item?.Id == source) { found = quantity <= item.Count; break; }
        if (!found) return CraftingResult.UnknownItem;
        ItemStore.PreparedItemChange? items;
        try
        {
            if (!store.TryPrepareItemTransfer(state.Collection.ItemContainer, cargo, source, quantity,
                    destinationSlot, out items)) return CraftingResult.CapacityExceeded;
        }
        catch (OverflowException) { return CraftingResult.Overflow; }
        catch (OutOfMemoryException) { return CraftingResult.CapacityExceeded; }
        catch (ArgumentException) { return CraftingResult.InvalidState; }
        catch (InvalidOperationException) { return CraftingResult.InvalidState; }
        if (!EconomyTransaction.TryBegin(store, out var transaction)) return CraftingResult.Busy;
        try
        {
            if (!transaction.TryInstall(items, installationStage: InstallationStage)) return CraftingResult.InstallationFailed;
            state.Revision++;
            transaction.Notify(committed);
            transaction.Notify(static value => value.Publish(), cargo);
            transaction.Notify(static value => value.Publish(), state.Collection.ItemContainer);
            Publish(ref transaction, state);
            return CraftingResult.Success;
        }
        finally { LastPublicationError ??= transaction.PublicationError; transaction.Dispose(); }
    }

    public void Advance(long tick)
    {
        if (store.Publishing || tick < _currentTick || tick < 0) return;
        _currentTick = tick;
        var attempts = 0;
        var skipped = 0;
        while (_nextActive is { } state && attempts < MaxCompletionsPerAdvance && skipped < _activeCount)
        {
            _nextActive = state.NextActive;
            if (tick < state.ActiveDeadlineTick) { skipped++; continue; }
            attempts++;
            if (CompleteExecution(state)) skipped = 0;
            else skipped++;
        }
    }

    private bool IsCatchingUp(CraftingQueueState state) =>
        state.TotalExecutions > 0 && state.ActiveDeadlineTick <= _currentTick;

    private void Activate(CraftingQueueState state)
    {
        if (_nextActive == null)
        {
            state.NextActive = state;
            state.PreviousActive = state;
            _nextActive = state;
        }
        else
        {
            state.NextActive = _nextActive;
            state.PreviousActive = _nextActive.PreviousActive;
            state.PreviousActive!.NextActive = state;
            _nextActive.PreviousActive = state;
        }
        _activeCount++;
    }

    private void Deactivate(CraftingQueueState state)
    {
        if (state.NextActive == null) return;
        if (--_activeCount == 0) _nextActive = null;
        else
        {
            state.PreviousActive!.NextActive = state.NextActive;
            state.NextActive.PreviousActive = state.PreviousActive;
            if (ReferenceEquals(_nextActive, state)) _nextActive = state.NextActive;
        }
        state.NextActive = null;
        state.PreviousActive = null;
    }

    private bool CompleteExecution(CraftingQueueState state)
    {
        if (state.Revision >= long.MaxValue - 1) return false;
        var batch = state.Batches[0];
        ItemStore.PreparedItemChange? items;
        long deadline;
        try
        {
            var next = batch.Remaining > 1 ? batch : state.Batches.Count > 1 ? state.Batches[1] : null;
            deadline = next == null ? 0 : checked(state.ActiveDeadlineTick + next.DurationTicks);
            if (!store.TryPrepareCraftingCompletion(state.Reserved, state.Collection.ItemContainer, batch.Recipe, out items)) return false;
        }
        catch (OverflowException) { return false; }
        catch (OutOfMemoryException) { return false; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        if (!EconomyTransaction.TryBegin(store, out var transaction)) return false;
        try
        {
            if (!transaction.TryInstall(items, installationStage: InstallationStage)) return false;
            batch.Remaining--;
            if (batch.Remaining == 0) state.Batches.RemoveAt(0);
            state.TotalExecutions--;
            if (state.TotalExecutions == 0) Deactivate(state);
            state.OutputSlotBudget -= batch.OutputSlots;
            state.QueuedDurationTicks -= batch.DurationTicks;
            state.ActiveDeadlineTick = deadline;
            state.Revision++;
            transaction.Notify(static value => value.Publish(), state.Collection.ItemContainer);
            Publish(ref transaction, state);
            return true;
        }
        finally { LastPublicationError ??= transaction.PublicationError; transaction.Dispose(); }
    }

    public void DestroyStation(long stationId)
    {
        if (store.Publishing) throw new InvalidOperationException("Cannot destroy crafting storage during publication.");
        _removed.Clear();
        foreach (var (key, state) in _queues)
        {
            if (key.Station != stationId) continue;
            Destroy(state);
            _removed.Add(key);
        }
        foreach (var key in _removed) _queues.Remove(key);
        _removed.Clear();
    }

    public void Clear()
    {
        if (store.Publishing) throw new InvalidOperationException("Cannot clear crafting storage during publication.");
        foreach (var state in _queues.Values) Destroy(state);
        _queues.Clear();
        _currentTick = -1;
    }

    private void Destroy(CraftingQueueState state)
    {
        Deactivate(state);
        state.Collection.Dispose();
        store.DestroyContainer(state.Reserved);
        state.Batches.Clear();
        state.TotalExecutions = 0;
        state.OutputSlotBudget = 0;
        state.QueuedDurationTicks = 0;
        state.ActiveDeadlineTick = 0;
        state.Destroyed = true;
    }

    private bool Owns(CraftingQueueState state) => !state.Destroyed &&
        _queues.TryGetValue((state.StationId, state.AccountId), out var registered) && ReferenceEquals(state, registered);

    private void Publish(ref EconomyTransaction transaction, CraftingQueueState state)
    {
        transaction.Notify(static value => value.Publish(), state);
        transaction.Notify(Changed, state);
    }
}
