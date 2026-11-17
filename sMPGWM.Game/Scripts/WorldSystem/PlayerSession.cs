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
        return ship.RequestItemTransfer(request);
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

    internal void AssignShip(ShipController? ship)
    {
        if (_disposed && ship != null) throw new ObjectDisposedException(nameof(PlayerSession));
        if (ship == ControlledShip) return;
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
