using sMPGWM.Scripts.GameplayDataSystem;
using System.Collections.Generic;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

internal sealed class InventoryViewState
{
    private readonly HashSet<ItemEntityId> _ids = new();
    private readonly HashSet<ItemEntityId> _known = new();
    private readonly List<InventoryEntry> _sorted = new();
    private InventorySnapshot? _reconciled;
    private PendingPlacement? _pendingPlacement;
    internal List<InventoryEntry> ProjectionMatches { get; } = new();
    internal Dictionary<ItemEntityId, InventoryEntry> ProjectionEntries { get; } = new();
    internal string SearchText { get; set; } = "";
    internal int SelectedTab { get; set; }
    internal int WeaponFilter { get; set; }
    internal string? SelectedCategoryId
    {
        get
        {
            var index = 1;
            foreach (var category in GameplayDefinitions.Current.ItemTabs.All)
            {
                if (index++ == SelectedTab) return category.Id;
            }
            return null;
        }
    }
    internal InventorySort AllSort { get; set; } = InventorySort.TypeAndTier;
    internal InventorySort CategorySort { get; set; } = InventorySort.TypeAndTier;
    internal InventorySort SelectedSort
    {
        get => SelectedTab == 0 ? AllSort : CategorySort;
        set
        {
            if (SelectedTab == 0) AllSort = value;
            else CategorySort = value;
        }
    }
    internal bool SortRequested { get; set; }
    internal List<ItemEntityId?> Layout { get; } = new();
    internal bool CanArrange => SelectedTab == 0 && string.IsNullOrWhiteSpace(SearchText);

    internal void ExpectPlacement(long expectedRevision, int destinationAddress, int visualSlot,
        string definitionId, int quantity, ItemEntityId? expectedId = null)
    {
        _pendingPlacement = _reconciled is { } before && before.Revision == expectedRevision &&
            expectedRevision >= 0 && expectedRevision < long.MaxValue && destinationAddress >= 0 && destinationAddress < before.Capacity &&
            visualSlot >= 0 && visualSlot < Layout.Count && quantity > 0
            ? new PendingPlacement(before, destinationAddress, visualSlot, definitionId, quantity, expectedId) : null;
    }

    internal void ClearPendingPlacement() => _pendingPlacement = null;

    internal void Reconcile(InventorySnapshot snapshot)
    {
        if (ReferenceEquals(_reconciled, snapshot) && !SortRequested) return;
        if (SortRequested) ClearPendingPlacement();
        var placement = TakeConfirmedPlacement(snapshot);
        if (placement != null) AllSort = InventorySort.Custom;
        _reconciled = snapshot;
        if (AllSort != InventorySort.Custom)
        {
            _sorted.Clear();
            _sorted.AddRange(snapshot.Occupied);
            _sorted.Sort(CompareEntries);
            Layout.Clear();
            foreach (var entry in _sorted) Layout.Add(entry.Entity.Id);
            while (Layout.Count < snapshot.Capacity) Layout.Add(null);
        }
        else
        {
            _ids.Clear();
            _known.Clear();
            foreach (var entry in snapshot.Occupied) _ids.Add(entry.Entity.Id);
            if (Layout.Count > snapshot.Capacity) Layout.RemoveRange(snapshot.Capacity, Layout.Count - snapshot.Capacity);
            for (var index = 0; index < Layout.Count; index++)
                if (Layout[index] is { } id)
                {
                    if (_ids.Contains(id)) _known.Add(id);
                    else Layout[index] = null;
                }
            while (Layout.Count < snapshot.Capacity) Layout.Add(null);
            var empty = 0;
            foreach (var entry in snapshot.Occupied)
                if (_known.Add(entry.Entity.Id))
                {
                    while (Layout[empty].HasValue) empty++;
                    Layout[empty++] = entry.Entity.Id;
                }
            if (placement != null) Place(snapshot.Slots[placement.Address]!.Id, placement.VisualSlot);
        }
        SortRequested = false;
    }

    private PendingPlacement? TakeConfirmedPlacement(InventorySnapshot snapshot)
    {
        if (_pendingPlacement is not { } pending || snapshot.Revision == pending.Before.Revision) return null;
        _pendingPlacement = null;
        if (!CanArrange || snapshot.Revision != pending.Before.Revision + 1 ||
            pending.Address >= snapshot.Capacity || pending.VisualSlot >= snapshot.Capacity ||
            snapshot.Slots[pending.Address] is not { } placed || placed.DefinitionId != pending.DefinitionId ||
            placed.Count != pending.Quantity) return null;
        if (pending.ExpectedId is { } expected) return placed.Id == expected ? pending : null;
        foreach (var item in pending.Before.Slots)
            if (item?.Id == placed.Id) return null;
        return pending;
    }

    internal sealed class PendingPlacement(InventorySnapshot before, int address, int visualSlot,
        string definitionId, int quantity, ItemEntityId? expectedId)
    {
        internal InventorySnapshot Before { get; } = before;
        internal int Address { get; } = address;
        internal int VisualSlot { get; } = visualSlot;
        internal string DefinitionId { get; } = definitionId;
        internal int Quantity { get; } = quantity;
        internal ItemEntityId? ExpectedId { get; } = expectedId;
    }

    private int CompareEntries(InventoryEntry left, InventoryEntry right) => InventoryProjection.Compare(left, right, AllSort);

    internal void Place(ItemEntityId source, int destination)
    {
        ClearPendingPlacement();
        var origin = Layout.IndexOf(source);
        if (origin < 0 || origin == destination) return;
        (Layout[origin], Layout[destination]) = (Layout[destination], Layout[origin]);
        AllSort = InventorySort.Custom;
    }
}
