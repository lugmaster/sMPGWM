using System;
using sMPGWM.Scripts.InventorySystem;

namespace sMPGWM.Scripts.NetworkSystem;

public sealed class CraftingView : IInventoryView
{
    public long Station { get; }
    public long Token { get; }
    public long Revision { get; }
    public InventorySnapshot InventorySnapshot { get; }
    public int ActiveRecipeIndex { get; }
    public long RemainingTicks { get; }
    public long PendingExecutions { get; }
    public long TotalExecutions { get; }
    public long Tick { get; }
    public CraftingQueueEntry[] Queue { get; }
    public event Action<InventorySnapshot>? Changed { add { } remove { } }

    internal CraftingView(long station, long token, long revision, InventorySnapshot inventory,
        int activeRecipeIndex, long remainingTicks, long pendingExecutions, long totalExecutions, long tick, CraftingQueueEntry[] queue)
    {
        Station = station; Token = token; Revision = revision; InventorySnapshot = inventory;
        ActiveRecipeIndex = activeRecipeIndex; RemainingTicks = remainingTicks;
        PendingExecutions = pendingExecutions; TotalExecutions = totalExecutions; Tick = tick; Queue = queue;
    }
}
