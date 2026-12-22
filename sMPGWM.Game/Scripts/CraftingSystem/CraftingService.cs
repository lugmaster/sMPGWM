using System;
using System.Collections.Generic;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.CraftingSystem;

public sealed class CraftingService
{
    public const int TicksPerSecond = SimulationTiming.StepsPerSecond;
    public const int MaxQueuedExecutions = 4096;
    public const int MaxCompletionsPerAdvance = 32;
    private CraftingQueueState? _nextActive;
    private int _activeCount;
    private readonly CraftingPlanner _planner = new();
    private long _currentTick = -1;
    private readonly Dictionary<(long Station, long Account), CraftingQueueState> _queues = new();
    private readonly List<(long Station, long Account)> _removed = new();
    private readonly ItemStore store;
    public Exception? LastPublicationError { get; private set; }
    public event Action<CraftingQueueState>? Changed;

    public CraftingService(ItemStore store)
    {
        this.store = store;
        store.PrepareCraftingTransactions();
    }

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
        int amount, long tick, Action? committed = null, CraftingDependencies? dependencies = null,
        bool craftSubcomponents = false)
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
        CraftingQueueState.Batch[] batches;
        int executions;
        long balance, outputSlots = 0, queuedDuration, deadline, groupId;
        try
        {
            groupId = checked(state.LastGroupId + 1);
            _planner.SetInventory(cargo.Entities, state.Collection.ItemContainer.Entities);
            var result = _planner.TryPlan(recipe, dependencies, craftSubcomponents, amount, state.Account.Balance,
                MaxQueuedExecutions - state.TotalExecutions, out var plan);
            if (result != CraftingResult.Success) return result;
            balance = checked(state.Account.Balance - plan!.TotalFee);
            executions = plan.TotalExecutions;
            batches = new CraftingQueueState.Batch[plan.Steps.Length];
            for (var index = 0; index < batches.Length; index++)
            {
                var step = plan.Steps[index];
                var duration = checked((long)Math.Ceiling(step.Recipe.ProductionTime * TicksPerSecond));
                if (duration <= 0 || step.Recipe.CraftingFee < 0) return CraftingResult.InvalidState;
                var slots = OutputSlots(step.Recipe.Output);
                for (var i = 0; i < step.Recipe.AdditionalOutputs.Count; i++)
                    slots = checked(slots + OutputSlots(step.Recipe.AdditionalOutputs[i]));
                // Splitting an output between reservation and collection can require one extra stack.
                if (step.ReservedOutputQuantity % step.Recipe.Output.Quantity != 0) slots = checked(slots + 1);
                outputSlots = checked(outputSlots + slots * step.Amount);
                batches[index] = new CraftingQueueState.Batch(step.Recipe, step.Amount, duration, slots, recipe.Id, groupId)
                    { ReservedOutputQuantity = step.ReservedOutputQuantity };
            }
            var totalOutputSlots = checked(state.OutputSlotBudget + outputSlots);
            if (totalOutputSlots > ItemContainer.MaxCapacity) return CraftingResult.CapacityExceeded;
            queuedDuration = checked(state.QueuedDurationTicks + plan.TotalDurationTicks);
            _ = checked(tick + queuedDuration);
            deadline = state.TotalExecutions == 0 ? checked(tick + batches[0].DurationTicks) : state.ActiveDeadlineTick;
            if (!store.TryPrepareCraftingReservation(cargo, state.Reserved, plan.RequiredComponents, 1,
                    state.Collection.ItemContainer, totalOutputSlots, out items)) return CraftingResult.CapacityExceeded;
            state.Batches.EnsureCapacity(state.Batches.Count + batches.Length);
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
            state.Batches.AddRange(batches);
            state.LastGroupId = groupId;
            state.TotalExecutions += executions;
            state.OutputSlotBudget += outputSlots;
            state.QueuedDurationTicks = queuedDuration;
            state.ActiveDeadlineTick = deadline;
            state.Revision++;
            transaction.Notify(committed);
            transaction.Notify(static value => value.Publish(), state.Collection.ItemContainer);
            transaction.Notify(static value => value.Publish(), cargo);
            transaction.Notify(static value => value.Publish(), state.Account);
            Publish(ref transaction, state);
            return CraftingResult.Success;
        }
        finally { LastPublicationError ??= transaction.PublicationError; transaction.Dispose(); }
    }

    private static long OutputSlots(CraftingComponentDefinition output)
    {
        var stackLimit = GameplayDefinitions.Current.Items.GetById(output.ItemId).StackLimit;
        return 1 + (output.Quantity - 1) / stackLimit;
    }

    public CraftingResult CancelRecipe(CraftingQueueState state, ItemContainer cargo, string recipeId,
        long tick, Action? committed = null) => string.IsNullOrEmpty(recipeId)
        ? CraftingResult.InvalidState : Cancel(state, cargo, recipeId, tick, committed);

    public CraftingResult CancelAll(CraftingQueueState state, ItemContainer cargo, long tick,
        Action? committed = null) => Cancel(state, cargo, null, tick, committed);

    private CraftingResult Cancel(CraftingQueueState state, ItemContainer cargo, string? recipeId,
        long tick, Action? committed)
    {
        if (store.Publishing) return CraftingResult.Busy;
        LastPublicationError = null;
        if (!Owns(state) || cargo.Disposed || ReferenceEquals(cargo, state.Reserved) ||
            ReferenceEquals(cargo, state.Collection.ItemContainer)) return CraftingResult.InvalidState;
        if (tick < 0) return CraftingResult.InvalidQuantity;
        if (IsCatchingUp(state)) return CraftingResult.Busy;
        if (state.TotalExecutions == 0) return CraftingResult.NothingToCancel;
        if (state.Revision >= long.MaxValue - 1 || state.Account.Revision >= long.MaxValue - 1) return CraftingResult.Overflow;
        ItemStore.PreparedItemChange? items;
        List<CraftingQueueState.Batch> retainedBatches;
        int executions = 0;
        long balance, duration = 0, slots = 0, deadline;
        try
        {
            var groups = new HashSet<long>();
            foreach (var batch in state.Batches)
                if (recipeId == null || batch.RequestedRecipeId == recipeId || batch.Recipe.Id == recipeId)
                    groups.Add(batch.GroupId);
            if (groups.Count == 0) return CraftingResult.NothingToCancel;
            retainedBatches = new List<CraftingQueueState.Batch>(state.Batches.Count);
            long refund = 0;
            foreach (var batch in state.Batches)
            {
                if (groups.Contains(batch.GroupId))
                    refund = checked(refund + batch.Recipe.CraftingFee * batch.Remaining);
                else
                {
                    retainedBatches.Add(batch);
                    executions = checked(executions + batch.Remaining);
                    duration = checked(duration + batch.DurationTicks * batch.Remaining);
                    slots = checked(slots + batch.OutputSlots * batch.Remaining);
                }
            }
            balance = checked(state.Account.Balance + refund);
            deadline = retainedBatches.Count == 0 ? 0 : ReferenceEquals(retainedBatches[0], state.Batches[0])
                ? state.ActiveDeadlineTick : checked(tick + retainedBatches[0].DurationTicks);
            var requirements = RetainedRequirements(retainedBatches);
            if (!store.TryPrepareCraftingCancellation(state.Reserved, cargo, state.Collection.ItemContainer,
                    requirements, out items)) return CraftingResult.CapacityExceeded;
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
            state.Batches.Clear();
            state.Batches.AddRange(retainedBatches);
            state.TotalExecutions = executions;
            state.OutputSlotBudget = slots;
            state.QueuedDurationTicks = duration;
            state.ActiveDeadlineTick = deadline;
            if (executions == 0) Deactivate(state);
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

    private static CraftingComponentDefinition[] RetainedRequirements(List<CraftingQueueState.Batch> batches)
    {
        var totals = new Dictionary<string, long>(StringComparer.Ordinal);
        var balance = new Dictionary<string, long>(StringComparer.Ordinal);
        var required = new Dictionary<string, long>(StringComparer.Ordinal);
        long group = -1;
        void FinishGroup()
        {
            foreach (var (id, count) in required) totals[id] = checked(totals.GetValueOrDefault(id) + count);
            balance.Clear();
            required.Clear();
        }
        foreach (var batch in batches)
        {
            if (group != batch.GroupId)
            {
                FinishGroup();
                group = batch.GroupId;
            }
            foreach (var input in batch.Recipe.RequiredComponents)
            {
                var deficit = checked(balance.GetValueOrDefault(input.ItemId) + input.Quantity * batch.Remaining);
                balance[input.ItemId] = deficit;
                if (deficit > required.GetValueOrDefault(input.ItemId)) required[input.ItemId] = deficit;
            }
            var output = batch.Recipe.Output.ItemId;
            balance[output] = checked(balance.GetValueOrDefault(output) - batch.ReservedOutputQuantity);
        }
        FinishGroup();
        var components = new CraftingComponentDefinition[totals.Count];
        var index = 0;
        foreach (var (id, count) in totals) components[index++] = new CraftingComponentDefinition(id, count);
        return components;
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

    public CraftingResult PickupAll(CraftingQueueState state, ItemContainer cargo, Action? committed = null)
    {
        if (store.Publishing) return CraftingResult.Busy;
        LastPublicationError = null;
        if (!Owns(state) || cargo.Disposed || ReferenceEquals(cargo, state.Collection.ItemContainer)) return CraftingResult.InvalidState;
        if (state.Revision >= long.MaxValue - 1) return CraftingResult.Overflow;
        ItemStore.PreparedItemChange? items;
        try
        {
            if (!store.TryPrepareCraftingPickupAll(state.Collection.ItemContainer, cargo, out items)) return CraftingResult.CapacityExceeded;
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
            if (!store.TryPrepareCraftingCompletion(state.Reserved, state.Collection.ItemContainer, batch.Recipe,
                    Math.Min(batch.ReservedOutputQuantity, batch.Recipe.Output.Quantity), out items)) return false;
        }
        catch (OverflowException) { return false; }
        catch (OutOfMemoryException) { return false; }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        if (!EconomyTransaction.TryBegin(store, out var transaction)) return false;
        try
        {
            if (!transaction.TryInstall(items, installationStage: InstallationStage)) return false;
            batch.ReservedOutputQuantity -= Math.Min(batch.ReservedOutputQuantity, batch.Recipe.Output.Quantity);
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
        finally
        {
            LastPublicationError ??= transaction.PublicationError;
            store.ReleaseCraftingTransaction();
            transaction.Dispose();
        }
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
