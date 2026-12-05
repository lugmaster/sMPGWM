using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

internal sealed class InventoryPanePresenter
{
    private InventorySnapshot? _snapshot;
    private long _viewRevision;

    internal void Invalidate()
    {
        _snapshot = null;
        _viewRevision++;
    }

    internal bool IsCurrent(InventorySnapshot snapshot)
    {
        if (ReferenceEquals(_snapshot, snapshot)) return true;
        if (_snapshot == null || _snapshot.Revision != snapshot.Revision || !SameItems(_snapshot.Slots, snapshot.Slots)) return false;
        _snapshot = snapshot;
        return true;
    }

    internal void Render(InventoryContainer view, InventorySnapshot snapshot, ItemVisuals visuals,
        Action<ClickableIcon, ItemCellBinding>? render = null)
    {
        if (IsCurrent(snapshot)) return;
        view.Render(snapshot, visuals, render);
        _snapshot = snapshot;
    }

    internal async Task PrepareAsync(InventoryContainer view, InventorySnapshot snapshot, InventoryViewState state,
        ItemVisuals visuals, Func<Task> yield, Action<ClickableIcon, ItemCellBinding>? render = null)
    {
        if (IsCurrent(snapshot)) return;
        var revision = _viewRevision;
        await view.PrepareAsync(snapshot, state, visuals, yield, render);
        if (revision == _viewRevision) _snapshot = snapshot;
    }

    internal static bool SameItems(IReadOnlyList<ItemEntity?> left, IReadOnlyList<ItemEntity?> right)
    {
        if (left.Count != right.Count) return false;
        for (var index = 0; index < left.Count; index++)
            if (left[index] != right[index]) return false;
        return true;
    }
}
