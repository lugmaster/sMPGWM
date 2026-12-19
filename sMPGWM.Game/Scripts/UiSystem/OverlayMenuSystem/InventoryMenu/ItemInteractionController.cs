using System;
using System.Collections.Generic;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

internal sealed class ItemInteractionController(IItemTransfers transfers)
{
    internal enum PlacementMode { Idle, Click, NativeDrag }

    internal Func<ItemCellBinding, ItemCellBinding, bool, TransferResult?>? Placement { get; set; }
    internal Func<string, long, bool, TransferResult>? EquipConsumable { get; set; }
    internal Action<ItemCellBinding, ItemCellBinding>? Placed { get; set; }
    internal Action<ItemEntity, HotbarAssignmentRequest>? ChooseAbility { get; set; }
    internal Action<TransferResult>? PlacementCompleted { get; set; }
    private ulong _session;
    private long _inventoryRevision;
    private long _equipmentRevision;
    private long _hotbarRevision;
    private long _mappingVersion;
    private ulong _dragToken;
    private ItemHotbarController? _hotbar;

    internal ItemCellBinding? Source { get; private set; }
    internal PlacementMode Mode { get; private set; }
    internal int Quantity { get; private set; }
    internal bool IsCarrying => Mode != PlacementMode.Idle;
    internal bool OwnsDrag(ulong token) => token != 0UL && token == _dragToken && Mode == PlacementMode.NativeDrag;
    internal TransferResult? Feedback { get; private set; }

    internal void BindHotbar(ItemHotbarController? controller)
    {
        Cancel();
        _hotbar = controller;
    }

    internal void SetSession(ulong session)
    {
        Cancel();
        _session = session;
    }

    internal void Cancel()
    {
        Source = null;
        Quantity = 0;
        Mode = PlacementMode.Idle;
        Feedback = null;
        _dragToken = 0UL;
    }

    internal ulong BeginDrag(ItemCellBinding source, long inventoryRevision, long equipmentRevision, long mappingVersion, int? quantity = null)
    {
        var selected = Source == source && IsCarrying ? Quantity : quantity;
        Cancel();
        Click(source, inventoryRevision, equipmentRevision, mappingVersion, selected);
        if (!IsCarrying) return 0UL;
        Mode = PlacementMode.NativeDrag;
        return _dragToken = RuntimeIds.Next();
    }

    internal TransferResult? ValidateDrag(ulong token, ItemCellBinding target) =>
        OwnsDrag(token) ? Evaluate(target, false) : null;

    internal TransferResult? Drop(ulong token, ItemCellBinding target)
    {
        if (!OwnsDrag(token)) return null;
        try { return Evaluate(target, true); }
        finally { Cancel(); }
    }

    internal void Refresh(long inventoryRevision, long equipmentRevision, long mappingVersion)
    {
        if (IsCarrying && (_inventoryRevision != inventoryRevision || _equipmentRevision != equipmentRevision ||
            _mappingVersion != mappingVersion || _hotbarRevision != (_hotbar?.Revision ?? 0))) Cancel();
    }

    internal void Click(ItemCellBinding target, long inventoryRevision, long equipmentRevision, long mappingVersion, int? quantity = null)
    {
        var wasCarrying = IsCarrying;
        Refresh(inventoryRevision, equipmentRevision, mappingVersion);
        if (wasCarrying && !IsCarrying || _session == 0UL) return;
        if (Source == null)
        {
            if (target.IsHotbar)
            {
                if (_hotbar == null || _hotbar.ValidateEdit(_session, target.Revision, target.HotbarPosition!.Value) != HotbarResult.Success ||
                    _hotbar.Entries[target.HotbarPosition.Value] == null) return;
            }
            else if (target.IsConsumableCell)
            {
                if (target.ConsumableId == "" || target.Revision != equipmentRevision) return;
            }
            else if (target.Entity == null || target.Revision !=
                (target.Location.InventoryAddress.HasValue ? inventoryRevision : equipmentRevision)) return;
            if (!target.IsHotbar && !target.IsConsumableCell && (quantity is <= 0 || quantity > target.Entity!.Count)) return;
            Source = target;
            Quantity = quantity ?? target.Entity?.Count ?? 0;
            Mode = PlacementMode.Click;
            _inventoryRevision = inventoryRevision;
            _equipmentRevision = equipmentRevision;
            _hotbarRevision = _hotbar?.Revision ?? 0;
            _mappingVersion = mappingVersion;
            return;
        }
        if (SameCell(Source, target)) { Cancel(); return; }
        var result = Evaluate(target, true);
        if (result is TransferResult.Success or TransferResult.Pending || IsStale(result)) Cancel();
        else Feedback = result;
    }

    internal TransferResult? Validate(ItemCellBinding target, Action<IReadOnlyList<ItemEntity?>>? previewEquipment = null)
    {
        if (Source == null) return null;
        var result = Evaluate(target, false, previewEquipment);
        if (IsStale(result)) Cancel();
        return result;
    }

    internal HotbarResult Clear(ItemCellBinding target) => !target.IsHotbar || _hotbar == null
        ? HotbarResult.IneligibleSource : _hotbar.Clear(_session, target.Revision, target.HotbarPosition!.Value);

    internal static bool SameCell(ItemCellBinding left, ItemCellBinding right) =>
        left.IsShortcut == right.IsShortcut && left.AbilityId == right.AbilityId &&
        left.RuntimeSlot == right.RuntimeSlot && left.ConsumableId == right.ConsumableId &&
        left.HotbarPosition == right.HotbarPosition && left.Location == right.Location;

    private TransferResult Evaluate(ItemCellBinding target, bool commit, Action<IReadOnlyList<ItemEntity?>>? previewEquipment = null)
    {
        var source = Source!;
        if (!target.IsHotbar)
        {
            if (source.IsHotbar || source.IsConsumableCell || source.IsShortcut || target.IsShortcut)
                return TransferResult.IncompatiblePlacement;
            if (target.IsConsumableCell)
            {
                if (target.Revision != _equipmentRevision) return TransferResult.StaleRevision;
                if (target.ConsumableId != "" || source.Address < 0 ||
                    source.Entity?.ItemDefinition is not ConsumableItemDefinition item) return TransferResult.IncompatiblePlacement;
                return EquipConsumable?.Invoke(item.Id, _equipmentRevision, commit) ?? TransferResult.InvalidSession;
            }
            if (target.Revision != (target.Location.InventoryAddress.HasValue ? _inventoryRevision : _equipmentRevision))
                return TransferResult.StaleRevision;
            if (source.RuntimeSlot != null && target.Address < 0 ||
                target.RuntimeSlot != null && source.Address < 0) return TransferResult.IncompatiblePlacement;
            var transferValidation = transfers.Validate(Request(target), previewEquipment);
            if (transferValidation != TransferResult.Success) return transferValidation;
            var placement = Placement?.Invoke(source, target, commit);
            if (placement.HasValue) return placement.Value;
            var result = commit ? transfers.Transfer(Request(target)) : transferValidation;
            if (commit) PlacementCompleted?.Invoke(result);
            if (commit && result == TransferResult.Success) Placed?.Invoke(source, target);
            return result;
        }
        if (_hotbar == null) return TransferResult.InvalidSession;
        var validation = _hotbar.ValidateEdit(_session, _hotbarRevision, target.HotbarPosition!.Value);
        if (validation != HotbarResult.Success) return Convert(validation);
        if (target.Revision != _hotbarRevision) return TransferResult.StaleRevision;
        if (source.ConsumableId is { } id)
            return Convert(_hotbar.AssignConsumable(_session, _hotbarRevision, target.HotbarPosition.Value, id, commit));
        if (source.IsHotbar)
            return commit ? Convert(_hotbar.Move(_session, _hotbarRevision, source.HotbarPosition!.Value, target.HotbarPosition.Value)) :
                Convert(_hotbar.ValidateMove(_session, _hotbarRevision, source.HotbarPosition!.Value, target.HotbarPosition.Value));
        var request = new HotbarAssignmentRequest(_session, _hotbarRevision, target.HotbarPosition.Value,
            source.Location, source.ModuleId ?? source.Entity!.Id, _inventoryRevision, _equipmentRevision);
        if (source.IsShortcut)
            request = request with { AbilityId = source.AbilityId, ToolAction = source.AbilityId == null };
        else if (source.RuntimeSlot != null)
            request = request with { AbilityId = source.Entity!.GetAbility(0).AbilityId };
        else if (source.SlotKey != null && source.Entity!.AbilityCount > 1)
        {
            var result = _hotbar.ValidateAssignment(request);
            if (result != HotbarResult.Success) return Convert(result);
            if (commit && ChooseAbility != null)
            {
                ChooseAbility(source.Entity, request);
                return TransferResult.Pending;
            }
        }
        return Convert(commit ? _hotbar.Assign(request) : _hotbar.ValidateAssignment(request));
    }

    private TransferRequest Request(ItemCellBinding target) => new(_session, Source!.Location, Source.ModuleId ?? Source.Entity!.Id,
        target.Location, target.ModuleId ?? target.Entity?.Id,
        target.Location.InventoryAddress.HasValue ? target.Revision : _inventoryRevision,
        target.Location.EquipmentSlotKey != null ? target.Revision : _equipmentRevision,
        Quantity < Source.Entity!.Count ? Quantity : null, Source.RuntimeSlot ?? target.RuntimeSlot);

    private static TransferResult Convert(HotbarResult result) => result switch
    {
        HotbarResult.Success => TransferResult.Success,
        HotbarResult.NoChange => TransferResult.NoChange,
        HotbarResult.StaleRevision => TransferResult.StaleRevision,
        HotbarResult.InvalidSession => TransferResult.InvalidSession,
        HotbarResult.InvalidLocation or HotbarResult.InvalidPosition => TransferResult.InvalidLocation,
        HotbarResult.Disposed => TransferResult.Disposed,
        HotbarResult.PublicationInProgress => TransferResult.PublicationInProgress,
        HotbarResult.IneligibleSource or HotbarResult.Unavailable => TransferResult.IncompatiblePlacement,
        _ => throw new ArgumentOutOfRangeException(nameof(result), result, null)
    };

    private static bool IsStale(TransferResult result) => result is TransferResult.InvalidSession or
        TransferResult.StaleRevision or TransferResult.StaleEntity or TransferResult.InvalidLocation or TransferResult.Disposed;
}
