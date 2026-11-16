using System;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

/// <summary>A connection's control binding. The world owns the ship's lifetime.</summary>
public sealed class PlayerSession : IDisposable
{
    public InventoryController? Inventory => ControlledShip?.Inventory;
    private bool _disposed;
    internal long ReplicaInventoryIdentity { get; set; }
    internal long ReplicaEquipmentIdentity { get; set; }
    internal long ReplicaGeneration { get; set; } = -1;


    public TransferResult Transfer(TransferRequest request)
    {
        if (_disposed) return TransferResult.Disposed;
        if (ControlledShip is not { } ship) return TransferResult.InvalidSession;
        var inventory = ship.Inventory;
        var equipment = ship.Equipment;
        if (!ReferenceEquals(inventory.Items, equipment.Items) ||
            !ItemCellResolver.TryResolve(request.Source, inventory, equipment, out var from) ||
            !ItemCellResolver.TryResolve(request.Destination, inventory, equipment, out var to)) return TransferResult.InvalidLocation;
        return inventory.Items.TransferItem(request.SourceEntity, from, to,
            request.Source.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision,
            request.Destination.InventoryAddress.HasValue ? request.InventoryRevision : request.EquipmentRevision, request.DestinationEntity);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AssignShip(null);
        ControlledShipChanged = null;
    }

    public int ControllingPeerId { get; init; }
    public long ControlGeneration { get; private set; }
    public ShipController? ControlledShip { get; private set; }
    public event Action<ShipController?, ShipController?>? ControlledShipChanged;

    public void AssignShip(ShipController? ship)
    {
        if (_disposed && ship != null) throw new ObjectDisposedException(nameof(PlayerSession));
        if (ship == ControlledShip) return;
        ship?.Agent?.AssignShip(null);
        if (ship?.ControllingPlayer is { } owner && owner != this) owner.AssignShip(null);
        var previous = ControlledShip;
        if (previous != null)
        {
            previous.SetLocalControl(false);
            previous.ControllingPlayer = null;
        }
        if (ship != null) ship.ControllingPlayer = this;
        checked { ControlGeneration++; }
        ControlledShip = ship;
        ControlledShipChanged?.Invoke(previous, ship);
    }

    internal void ApplyGeneration(long generation) => ControlGeneration = generation;
}
