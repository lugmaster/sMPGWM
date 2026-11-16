using System;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.PlayerControllerSystem;

internal sealed class LocalPlayerBindings : IDisposable
{
    private readonly PlayerController _player;
    private readonly NetworkManager _network;
    private readonly UiCanvas _canvas;
    private readonly InventoryEquipmentTransferService _transfers;
    private readonly ItemHotbarController _hotbar;
    private readonly AbilityTargetingController _targeting;
    private PlayerSession? _owner;
    private bool _disposed;
    private ShipController? _boundShip;
    private bool _admissionAvailable;

    public LocalPlayerBindings(PlayerController player, NetworkManager network, UiCanvas canvas,
        InventoryEquipmentTransferService transfers, ItemHotbarController hotbar,
        AbilityTargetingController targeting)
    {
        _player = player; _network = network; _canvas = canvas; _transfers = transfers;
        _hotbar = hotbar; _targeting = targeting;
        player.ParticipantChanged += Bind;
        network.ItemBindingChanged += Refresh;
        hotbar.EquipmentAbilitiesAvailable = () => _network.ItemBaselineReady && _boundShip?.Runtime is { IsAlive: true, AbilityAdmissionAvailable: true };
        Bind(player.Participant);
    }

    private void Bind(PlayerSession? owner)
    {
        if (_owner != null) _owner.ControlledShipChanged -= ShipChanged;
        UnbindPresentation();
        if (!_network.World.AuthoritativeItems && _owner?.ControlledShip is { } previous)
        {
            previous.EvictEquipmentReplica();
            previous.Inventory.Items.EvictReplica(previous.Inventory.Container);
        }
        _owner = owner;
        if (_owner != null) _owner.ControlledShipChanged += ShipChanged;
        _network.ResetItemBinding();
    }

    private void ShipChanged(ShipController? previous, ShipController? next)
    {
        UnbindPresentation();
        if (!_network.World.AuthoritativeItems && previous != null)
        {
            previous.EvictEquipmentReplica();
            previous.Inventory.Items.EvictReplica(previous.Inventory.Container);
        }
        _network.ResetItemBinding();
    }

    private void RuntimeChanged()
    {
        var available = _boundShip?.Runtime is { IsAlive: true, AbilityAdmissionAvailable: true };
        if (available == _admissionAvailable) return;
        _admissionAvailable = available;
        _hotbar.InvalidateAvailability();
    }

    private void UnbindPresentation()
    {
        if (_boundShip != null) _boundShip.Runtime.Changed -= RuntimeChanged;
        _boundShip = null;
        _admissionAvailable = false;
        _transfers.Unbind();
        _targeting.BindEquipment(null);
        _canvas.UnbindInventory();
        _hotbar.Unbind();
    }

    private void Refresh()
    {
        if (_disposed) return;
        UnbindPresentation();
        if (!_network.ItemBaselineReady || _owner?.ControlledShip is not { } ship) return;
        _boundShip = ship;
        _admissionAvailable = ship.Runtime.IsAlive && ship.Runtime.AbilityAdmissionAvailable;
        ship.Runtime.Changed += RuntimeChanged;
        _transfers.Rebind(ship.Inventory, ship.Equipment);
        _transfers.Ready = true;
        _hotbar.Rebind(ship.Inventory, ship.Equipment);
        _canvas.BindInventory(ship.Inventory, ship.Equipment, _transfers);
        _canvas.BindHotbar(_hotbar, Array.Empty<sMPGWM.Scripts.UtilitySystem.UiComponents.IconDefinition>());
        _targeting.BindEquipment(ship.Equipment);
    }

    public void VerifyReady()
    {
        if (_disposed || _owner == null || _owner != _player.Participant ||
            _boundShip == null || _boundShip != _owner.ControlledShip ||
            !_network.ItemBaselineReady || !_transfers.Ready || !_hotbar.IsBound)
            throw new InvalidOperationException("Local inventory, equipment, and ship bindings are incomplete.");
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _player.ParticipantChanged -= Bind;
        _network.ItemBindingChanged -= Refresh;
        if (_owner != null) _owner.ControlledShipChanged -= ShipChanged;
        UnbindPresentation();
        _hotbar.EquipmentAbilitiesAvailable = null;
    }
}
