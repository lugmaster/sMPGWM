using System;
using System.Collections.Generic;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.CraftingSystem;

public sealed class CraftingQueueState
{
    public long StationId { get; }
    public long AccountId => Account.RuntimeId;
    public InventoryController Collection { get; }
    public long Revision { get; internal set; }
    public int TotalExecutions { get; internal set; }
    public int PendingExecutions => Math.Max(0, TotalExecutions - 1);
    public string ActiveRecipeId => Batches.Count == 0 ? "" : Batches[0].Recipe.Id;
    public long ActiveDeadlineTick { get; internal set; }
    public bool Destroyed { get; internal set; }
    public event Action? Changed;

    internal CraftingQueueState? NextActive { get; set; }
    internal CraftingQueueState? PreviousActive { get; set; }
    internal CurrencyAccount Account { get; }
    internal ItemContainer Reserved { get; }
    internal List<Batch> Batches { get; } = new();
    internal long OutputSlotBudget { get; set; }
    internal long QueuedDurationTicks { get; set; }
    internal long LastGroupId { get; set; }

    internal CraftingQueueState(ItemStore store, long stationId, CurrencyAccount account)
    {
        StationId = stationId;
        Account = account;
        Collection = new InventoryController(store);
        Reserved = store.CreateContainer(0, InventoryController.GrowthChunk);
    }

    public long ActiveRemainingTicks(long tick) => TotalExecutions == 0 ? 0 : Math.Max(0, ActiveDeadlineTick - tick);

    internal void Publish() => Changed?.Invoke();

    internal sealed class Batch(CraftingRecipeDefinition recipe, int remaining, long durationTicks, long outputSlots,
        string requestedRecipeId, long groupId)
    {
        internal CraftingRecipeDefinition Recipe { get; } = recipe;
        internal string RequestedRecipeId { get; } = requestedRecipeId;
        internal long GroupId { get; } = groupId;
        internal int Remaining { get; set; } = remaining;
        internal long ReservedOutputQuantity { get; set; }
        internal long DurationTicks { get; } = durationTicks;
        internal long OutputSlots { get; } = outputSlots;
    }
}
