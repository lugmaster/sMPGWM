using System;
using System.Collections.Generic;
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
    private bool _selectionInitialized;
    private long _selectionHotbarRevision = -1;
    private IReadOnlyList<HotbarBinding?>? _selectionBindings;
    private ShipController? _selectionShip;

    public LocalPlayerBindings(PlayerController player, NetworkManager network, UiCanvas canvas,
        InventoryEquipmentTransferService transfers, ItemHotbarController hotbar,
        AbilityTargetingController targeting)
    {
        _player = player; _network = network; _canvas = canvas; _transfers = transfers;
        _hotbar = hotbar; _targeting = targeting;
        player.ParticipantChanged += Bind;
        network.ItemBindingChanged += Refresh;
        hotbar.Changed += HotbarChanged;
        hotbar.EquipmentAbilitiesAvailable = () => _network.ItemBaselineReady && _boundShip?.ShipRuntime is { IsAlive: true, AbilityAdmissionAvailable: true };
        hotbar.AbilityAvailable = AbilityAvailable;
        hotbar.OrbDeployed = (id, source) => _boundShip != null && network.GameWorld.HasOrb(_boundShip.EntityId,
            source.Entity, network.AbilityRuntime.GameplayCatalogues.AbilityDefinitions.GetIndexById(id));
        network.GameWorld.OrbsChanged += hotbar.InvalidateAvailability;
        hotbar.Deadline = (id, source) => _boundShip?.ShipRuntime.AbilityDeadline(id, source) ?? 0;
        hotbar.Tick = transfers.Tick = () => _boundShip == null ? 0 :
            _network.AbilityPresentationTick(_boundShip.ShipRuntime.AuthoritativeTick);
        Bind(player.PlayerSession);
    }

    private void Bind(PlayerSession? owner)
    {
        if (_owner != null) _owner.ControlledShipChanged -= ShipChanged;
        UnbindPresentation();
        if (!_network.GameWorld.AuthoritativeItems && _owner?.ControlledShip is { } previous)
        {
            previous.EvictEquipmentReplica();
            previous.InventoryController.ItemStore.EvictReplica(previous.InventoryController.ItemContainer);
        }
        _owner = owner;
        if (_owner != null) _owner.ControlledShipChanged += ShipChanged;
        _network.ResetItemBinding();
    }

    private void ShipChanged(ShipController? previous, ShipController? next)
    {
        UnbindPresentation();
        if (!_network.GameWorld.AuthoritativeItems && previous != null)
        {
            previous.EvictEquipmentReplica();
            previous.InventoryController.ItemStore.EvictReplica(previous.InventoryController.ItemContainer);
        }
        _network.ResetItemBinding();
    }

    private void RuntimeChanged()
    {
        _hotbar.RefreshAbilityState(_boundShip?.ShipRuntime.Hightech ?? default);
        var available = _boundShip?.ShipRuntime is { IsAlive: true, AbilityAdmissionAvailable: true };
        if (available == _admissionAvailable) return;
        _admissionAvailable = available;
        _hotbar.InvalidateAvailability();
    }

    private bool AbilityAvailable(AbilitySourceEntry entry, AbilitySource source)
    {
        var id = entry.AbilityId;
        if (!_network.ItemBaselineReady || _boundShip?.ShipRuntime is not { AbilityAdmissionAvailable: true } runtime ||
            runtime.IsAbilityOnCooldown(id, source, _network.AbilityPresentationTick(runtime.AuthoritativeTick))) return false;
        return _network.AbilityRuntime.GameplayCatalogues.AbilityDefinitions.TryGetPlan(id, out var plan) &&
            AbilityEligibility.CasterRejection(plan.Definition, runtime) == null;
    }

    public void InitializeAbilitySelection(ItemHotbarSnapshot? savedHotbar)
    {
        if (_selectionInitialized) throw new InvalidOperationException("Local ability selection is already initialized.");
        var ship = _boundShip ?? throw new InvalidOperationException("Bind the local ship before initializing ability selection.");
        if (savedHotbar != null) _hotbar.RestoreState(savedHotbar);
        else if (ship.AbilitySelection.Entries.Count != 0)
        {
            var bindings = new HotbarBinding?[ItemHotbarState.PositionCount];
            var position = 0;
            foreach (var entry in ship.AbilitySelection.Entries)
            {
                if (entry.Kind == AbilitySourceKind.Equipment)
                    bindings[position++] = new EquipmentAbilityHotbarBinding(entry.Key, entry.AbilityId);
                else if (entry.Kind == AbilitySourceKind.Consumable)
                    bindings[position++] = new ConsumableHotbarBinding(entry.Key);
                else continue;
                if (position == bindings.Length) break;
            }
            _hotbar.RestoreState(new ItemHotbarSnapshot(0, bindings));
        }
        _selectionInitialized = true;
        _selectionHotbarRevision = _hotbar.Revision;
        _selectionBindings = _hotbar.Entries;
        _selectionShip = ship;
        if (savedHotbar != null) ship.AbilitySelection.Replace(_hotbar.CaptureAbilitySelection());
        _network.RequestAbilitySelection(ship.AbilitySelection.Entries, _hotbar.CaptureToolSelection());
    }

    private void HotbarChanged() => SynchronizeAbilitySelection(false);

    private void SynchronizeAbilitySelection(bool force)
    {
        if (!_selectionInitialized || _boundShip is not { } ship || !_hotbar.IsBound ||
            !force && _selectionHotbarRevision == _hotbar.Revision &&
            ReferenceEquals(_selectionBindings, _hotbar.Entries)) return;
        var changed = _selectionHotbarRevision != _hotbar.Revision ||
            !ReferenceEquals(_selectionBindings, _hotbar.Entries) || !ReferenceEquals(_selectionShip, ship);
        _selectionHotbarRevision = _hotbar.Revision;
        _selectionBindings = _hotbar.Entries;
        _selectionShip = ship;
        if (changed) ship.AbilitySelection.Replace(_hotbar.CaptureAbilitySelection());
        _network.RequestAbilitySelection(ship.AbilitySelection.Entries, _hotbar.CaptureToolSelection());
    }

    private void UnbindPresentation()
    {
        _player.ShipSensorController?.Bind(null);
        if (_boundShip != null) _boundShip.ShipRuntime.Changed -= RuntimeChanged;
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
        _admissionAvailable = ship.ShipRuntime.IsAlive && ship.ShipRuntime.AbilityAdmissionAvailable;
        ship.ShipRuntime.Changed += RuntimeChanged;
        _transfers.Rebind(ship.InventoryController, ship.EquipmentController);
        _transfers.Ready = true;
        _hotbar.Rebind(ship.InventoryController, ship.EquipmentController);
        _boundShip = ship;
        RuntimeChanged();
        _player.ShipSensorController?.Bind(ship);
        _canvas.BindInventory(ship.InventoryController, ship.EquipmentController, _transfers);
        _canvas.BindHotbar(_hotbar, Array.Empty<sMPGWM.Scripts.UtilitySystem.UiComponents.IconDefinition>());
        _targeting.BindEquipment(ship.EquipmentController);
        SynchronizeAbilitySelection(true);
    }

    public void VerifyReady()
    {
        if (_disposed || _owner == null || _owner != _player.PlayerSession ||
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
        _network.GameWorld.OrbsChanged -= _hotbar.InvalidateAvailability;
        _hotbar.OrbDeployed = null;
        _hotbar.Changed -= HotbarChanged;
        if (_owner != null) _owner.ControlledShipChanged -= ShipChanged;
        UnbindPresentation();
        _hotbar.EquipmentAbilitiesAvailable = null;
        _hotbar.AbilityAvailable = null;
        _hotbar.Deadline = null;
        _hotbar.Tick = _transfers.Tick = null;
        _selectionShip = null;
    }
}
