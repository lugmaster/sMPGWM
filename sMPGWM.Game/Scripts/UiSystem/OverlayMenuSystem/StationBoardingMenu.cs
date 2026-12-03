using System;
using Godot;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class StationBoardingMenu : GameOverlayMenu
{
    protected override string ScreenTitle => "Station Boarding";
    private static readonly InventorySnapshot EmptyInventory = new(0, Array.Empty<ItemEntity?>());
    private readonly ItemVisuals _visuals = new();
    private IInventoryView? _inventory;
    private InventoryContainer _stationView = null!;
    private InventoryContainer _playerView = null!;

    protected override void OnReady()
    {
        base.OnReady();
        _stationView = GetNode<InventoryContainer>("%StationInventory/InventoryContainer");
        _playerView = GetNode<InventoryContainer>("%PlayerInventory/InventoryContainer");
        _stationView.Bind(new InventoryViewState());
        _playerView.Bind(new InventoryViewState());
        _stationView.ViewChanged += RefreshStation;
        _playerView.ViewChanged += RefreshPlayer;
        KeyBindingSettings.BindingsChanged += RefreshBindings;
        RefreshBindings();
        RefreshStation();
        RefreshPlayer();
    }

    internal void Bind(IInventoryView inventory, string stationName)
    {
        if (_inventory != null) _inventory.Changed -= RefreshInventory;
        _inventory = inventory;
        _inventory.Changed += RefreshInventory;
        GetNode<Label>("%StationInventory/InventoryLabel").Text = stationName;
        GetNode<Label>("%PlayerInventory/InventoryLabel").Text = "Ship Cargo";
        RefreshPlayer();
    }

    private void RefreshBindings() => GetNode<Label>("%DepartureHint").Text =
        "Close to lift off  |  " + StationInputBindings.Label("LiftOff") + ": Lift Off";
    private void RefreshStation() => _stationView.Render(EmptyInventory, _visuals);
    private void RefreshPlayer()
    {
        if (_inventory != null && _playerView != null) RefreshInventory(_inventory.InventorySnapshot);
    }
    private void RefreshInventory(InventorySnapshot snapshot) => _playerView.Render(snapshot, _visuals);

    public override void _ExitTree()
    {
        if (_inventory != null) _inventory.Changed -= RefreshInventory;
        _inventory = null;
        KeyBindingSettings.BindingsChanged -= RefreshBindings;
        if (_stationView != null) { _stationView.ViewChanged -= RefreshStation; _stationView.Unbind(); }
        if (_playerView != null) { _playerView.ViewChanged -= RefreshPlayer; _playerView.Unbind(); }
        base._ExitTree();
    }
}
