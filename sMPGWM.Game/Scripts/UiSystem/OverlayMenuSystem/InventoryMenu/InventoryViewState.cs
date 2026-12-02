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
    internal int AllSort { get; set; }
    internal int CategorySort { get; set; }
    internal int SelectedSort { get => SelectedTab == 0 ? AllSort : CategorySort; set { if (SelectedTab == 0) AllSort = value; else CategorySort = value; } }
    internal bool SortRequested { get; set; }
    internal List<ItemEntityId?> Layout { get; } = new();
    internal bool CanArrange => SelectedTab == 0 && string.IsNullOrWhiteSpace(SearchText);

    internal void Reconcile(InventorySnapshot snapshot)
    {
        if (ReferenceEquals(_reconciled, snapshot) && !SortRequested) return;
        var initial = Layout.Count == 0;
        _reconciled = snapshot;
        if ((initial || SortRequested) && AllSort != 2)
        {
            _sorted.Clear();
            foreach (var entry in snapshot.Occupied) _sorted.Add(entry);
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
            for (var index = 0; index < Layout.Count; index++)
                if (Layout[index] is { } id)
                {
                    if (_ids.Contains(id)) _known.Add(id);
                    else Layout[index] = null;
                }
            while (Layout.Count < snapshot.Capacity) Layout.Add(null);
            if (Layout.Count > snapshot.Capacity) Layout.RemoveRange(snapshot.Capacity, Layout.Count - snapshot.Capacity);
            var empty = 0;
            foreach (var entry in snapshot.Occupied)
                if (_known.Add(entry.Entity.Id))
                {
                    while (Layout[empty].HasValue) empty++;
                    Layout[empty++] = entry.Entity.Id;
                }
        }
        SortRequested = false;
    }

    private int CompareEntries(InventoryEntry left, InventoryEntry right) => InventoryProjection.Compare(left, right, AllSort);

    internal void Place(ItemEntityId source, int destination)
    {
        var origin = Layout.IndexOf(source);
        if (origin < 0 || origin == destination) return;
        (Layout[origin], Layout[destination]) = (Layout[destination], Layout[origin]);
        AllSort = 2;
    }
}
