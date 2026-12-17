using System;
using System.Collections.Generic;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.EquipmentSystem;

/// <summary>Adapts inventory UI edit sessions and cell addresses to the shared item system.</summary>
public sealed class InventoryEquipmentTransferService : IDisposable, IItemTransfers
{
    private InventoryController? _inventory;
    private EquipmentController? _equipment;
    private ulong _session;
    internal Func<long>? Tick { get; set; }
    private bool _disposed;
    private Func<TransferRequest, TransferResult>? _authority;

    public void SetAuthority(Func<TransferRequest, TransferResult> authority) => _authority = authority;

    public InventoryEquipmentTransferService(InventoryController inventory, EquipmentController equipment)
    {
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(equipment);
        if (!ReferenceEquals(inventory.ItemStore, equipment.ItemStore))
            throw new ArgumentException("Inventory and equipment must use the same ItemSystem.");
        _inventory = inventory;
        _equipment = equipment;
    }

    public InventoryEquipmentTransferService() { Ready = false; }

    public void Unbind()
    {
        RevokeEditSession();
        Ready = false;
        _inventory = null;
        _equipment = null;
    }

    public bool Ready { get; set; } = true;

    public void Rebind(InventoryController inventory, EquipmentController equipment)
    {
        RevokeEditSession();
        if (!ReferenceEquals(inventory.ItemStore, equipment.ItemStore))
            throw new ArgumentException("Containers must share an item authority.");
        _inventory = inventory;
        _equipment = equipment;
    }

    public ulong OpenEditSession()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_inventory?.ItemStore.Publishing == true) throw new InvalidOperationException("Cannot open an edit session during publication.");
        return _session = Ready ? RuntimeIds.Next() : 0UL;
    }

    public void RevokeEditSession() => _session = 0UL;
    public TransferResult Validate(TransferRequest request, Action<IReadOnlyList<ItemEntity?>>? previewEquipment = null) =>
        Execute(request, false, previewEquipment);
    public TransferResult Transfer(TransferRequest request)
    {
        var validation = Execute(request, false);
        if (validation != TransferResult.Success) return validation;
        return _authority != null ? _authority(request) : Execute(request, true);
    }

    private TransferResult Execute(TransferRequest request, bool commit, Action<IReadOnlyList<ItemEntity?>>? previewEquipment = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (_disposed) return TransferResult.Disposed;
        if (_inventory == null || _equipment == null) return TransferResult.InvalidSession;
        if (_inventory.Availability == InventoryResult.Disposed ||
            _equipment.Availability == TransferResult.Disposed) return TransferResult.Disposed;
        if (_inventory.Availability == InventoryResult.PublicationInProgress ||
            _equipment.Availability == TransferResult.PublicationInProgress) return TransferResult.PublicationInProgress;
        if (!Ready || _session == 0UL || request.EditSession != _session) return TransferResult.InvalidSession;
        if (!ItemCellResolver.TryResolve(request.Source, _inventory, _equipment, out var source) || !ItemCellResolver.TryResolve(request.Destination, _inventory, _equipment, out var destination))
            return TransferResult.InvalidLocation;
        if (request.RuntimeSlot.HasValue)
            return request.TransferRuntime(_inventory.ItemStore, source, destination, Tick?.Invoke() ?? 0, commit, previewEquipment);
        var sourceRevision = request.Source.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision;
        var destinationRevision = request.Destination.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision;
        return _inventory.ItemStore.TransferItem(request.SourceEntity, source, destination,
            sourceRevision, destinationRevision, request.DestinationEntity, commit, request.Quantity,
            previewEquipment == null || source.ContainerId == destination.ContainerId ? null : (_equipment.ItemContainer, previewEquipment));
    }

    public void Dispose() { RevokeEditSession(); _disposed = true; }
}
