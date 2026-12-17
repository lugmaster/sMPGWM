using System;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Scripts.WorldSystem;

/// <summary>A connection's control binding. The world owns the ship's lifetime.</summary>
public sealed class PlayerSession : IDisposable
{
    public EconomySystem.CurrencyAccount? Account { get; internal set; }
    public InventoryController? InventoryController => ControlledShip?.InventoryController;
    private bool _disposed;
    internal long ReplicaInventoryIdentity { get; set; }
    internal long ReplicaEquipmentIdentity { get; set; }
    internal long ReplicaGeneration { get; set; } = -1;


    public TransferResult Transfer(TransferRequest request, long tick = 0)
    {
        if (_disposed) return TransferResult.Disposed;
        if (ControlledShip is not { } ship) return TransferResult.InvalidSession;
        return ship.RequestItemTransfer(request, tick);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        AssignShip(null);
        ControlledShipChanged = null;
        BindingRevisionChanged = null;
        Respawning = null;
    }

    public int ControllingPeerId { get; init; }
    public long ControlGeneration { get; private set; }
    public ShipController? ControlledShip { get; private set; }
    public event Action<ShipController?, ShipController?>? ControlledShipChanged;
    public event Action? Respawning;
    internal event Action? BindingRevisionChanged;
    public Vector2 SpawnOrigin { get; internal set; }
    public float SpawnRotation { get; internal set; }
    internal long RespawnDeadlineTick { get; set; } = -1;
    internal bool RespawnRequested { get; set; }
    internal bool? RequestedWeaponPower { get; set; }
    internal TargetCategories? RequestedAttackPermissions { get; set; }

    internal void ClearWeaponRequests()
    {
        RequestedWeaponPower = null;
        RequestedAttackPermissions = null;
    }

    internal void ApplyWeaponRequests(long tick)
    {
        var power = RequestedWeaponPower;
        var permissions = RequestedAttackPermissions;
        if (power == null && permissions == null) return;
        ClearWeaponRequests();
        if (ControlledShip is not { } ship) return;
        var runtime = ship.ShipRuntime;
        if (permissions.HasValue) runtime.SetAttackPermissions(permissions.Value);
        if (power.HasValue && power != runtime.WeaponSystemsEnabled && !ship.Docking.ControlsLocked)
            runtime.TryToggleWeaponSystems(tick);
    }

    internal void BeginRespawn() => Respawning?.Invoke();

    internal void CompleteRespawn()
    {
        ClearWeaponRequests();
        ControlGeneration = checked(ControlGeneration + 1);
        RespawnDeadlineTick = -1;
        RespawnRequested = false;
        BindingRevisionChanged?.Invoke();
        ControlledShipChanged?.Invoke(ControlledShip, ControlledShip);
    }

    internal void AssignShip(ShipController? ship)
    {
        if (_disposed && ship != null) throw new ObjectDisposedException(nameof(PlayerSession));
        if (ship?.Definition?.Enemy != null) throw new ArgumentException("Players cannot control enemy ships.", nameof(ship));
        if (ship == ControlledShip) return;
        ClearWeaponRequests();
        var previous = ControlledShip;
        if (previous != null)
        {
            previous.SetLocalControl(false);
            previous.ControllingPlayer = null;
        }
        if (ship != null) ship.ControllingPlayer = this;
        checked { ControlGeneration++; }
        ControlledShip = ship;
        RespawnDeadlineTick = -1;
        RespawnRequested = false;
        BindingRevisionChanged?.Invoke();
        ControlledShipChanged?.Invoke(previous, ship);
    }

    internal void ApplyGeneration(long generation)
    {
        if (ControlGeneration == generation) return;
        ControlGeneration = generation;
        BindingRevisionChanged?.Invoke();
    }
}
