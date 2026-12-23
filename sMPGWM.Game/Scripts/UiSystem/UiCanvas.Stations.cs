using System;
using System.Threading.Tasks;
using Godot;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

namespace sMPGWM.Scripts.UiSystem;

public partial class UiCanvas
{
    private StationCommunications _communications = null!;
    private StationBoardingMenu? _boardingMenu;
    private StationBoardingMenu? _retainedBoardingMenu;
    private Control? _boardingHost;
    private ShipController? _stationShip;
    private Label _stationHint = null!;
    private int _stationHintState = -1;
    private long _requestedStationId;

    private void InitializeStationPresentation()
    {
        _communications = _playerHud.GetNode<StationCommunications>("RadarAnchor/StationCommunications");
        _communications.PrimaryRequested += SelectStationAction;
        _communications.TakeOffRequested += RequestStationLiftoff;
        _windowManager.StationInput = HandleStationInput;
        _stationHint = _playerHud.GetNode<Label>("RadarAnchor/StationHint");
        KeyBindingSettings.BindingsChanged += RefreshStationHint;
    }

    private void BindStationNetwork(NetworkManager? network)
    {
        if (_network != null)
        {
            _network.StationRequestFinished -= StationRequestFinished;
            _network.StationPermissionExpired -= StationPermissionExpired;
            _network.StationCeaseFire -= StationCeaseFire;
        }
        CloseStationPresentation();
        DiscardBoarding();
        if (network != null)
        {
            network.StationRequestFinished += StationRequestFinished;
            network.StationPermissionExpired += StationPermissionExpired;
            network.StationCeaseFire += StationCeaseFire;
        }
    }

    private void EndStationPresentation()
    {
        BindStationNetwork(null);
        KeyBindingSettings.BindingsChanged -= RefreshStationHint;
        if (_communications != null)
        {
            _communications.PrimaryRequested -= SelectStationAction;
            _communications.TakeOffRequested -= RequestStationLiftoff;
        }
        _windowManager.StationInput = null;
    }

    private void CloseStationPresentation()
    {
        _communications?.Close();
        ReleaseBoarding();
        _stationShip = null;
        _requestedStationId = 0;
        _stationHintState = -1;
        if (_stationHint != null) _stationHint.Text = "";
    }

    private void UpdateStationPresentation()
    {
        if (_communications == null) return;
        var ship = _navigationEnabled ? _network?.GameWorld.LocalParticipant?.ControlledShip : null;
        if (!ReferenceEquals(ship, _stationShip))
        {
            CloseStationPresentation();
            _stationShip = ship;
        }
        if (ship == null || !ship.ShipRuntime.IsAlive)
        {
            if (_communications.Visible || _boardingMenu != null || _stationHintState != -1) CloseStationPresentation();
            return;
        }
        var docking = ship.Docking;
        if (_boardingMenu != null && !docking.IsDocked) ReleaseBoarding();
        var selected = _sensors?.SelectedTarget?.Station;
        UpdateCommunications(ship, selected);
        var hint = docking.Phase == StationDockingPhase.Landing ? 1 :
            !_communications.Visible && !docking.IsDocked && selected?.Definition.HasHubs == true ? 0 : -1;
        if (hint == _stationHintState) return;
        _stationHintState = hint;
        RefreshStationHint();
    }

    private void UpdateCommunications(ShipController ship, SpaceStationInstance? selected)
    {
        var docking = ship.Docking;
        var dialogue = _communications.Dialogue;
        if (docking.IsDocked)
        {
            if (!HasBlockingWindow && (dialogue != StationDialogue.Board || _communications.StationId != docking.StationId) &&
                _network!.GameWorld.TryGetSpaceStation(docking.StationId, out var station))
                _communications.Open(station.Id, station.Definition.DisplayName, StationDialogue.Board);
            return;
        }
        if (!_communications.Visible) return;
        if (docking.ControlsLocked || dialogue == StationDialogue.Board ||
            dialogue == StationDialogue.Retraction && docking.HasPermission)
        {
            _communications.Close();
            return;
        }
        if (dialogue is StationDialogue.Retraction or StationDialogue.CeaseFire) return;
        if (selected == null || selected.Id != _communications.StationId ||
            dialogue == StationDialogue.WeaponsActive && !ship.ShipRuntime.WeaponSystemsEnabled)
            _communications.Close();
        else if (dialogue != StationDialogue.WeaponsActive && ContactChanged(ship))
            OpenCommunications(ship, selected);
    }

    private bool ContactChanged(ShipController ship)
    {
        var cleared = ship.Docking.StationId == _communications.StationId;
        return ship.ShipRuntime.WeaponSystemsEnabled || cleared != (_communications.Dialogue == StationDialogue.Land);
    }

    private void RefreshStationHint()
    {
        if (_stationHint == null) return;
        _stationHint.Text = _stationHintState switch
        {
            0 => StationInputBindings.Label("Communications") + ": Communications",
            1 => "Landing...",
            _ => ""
        };
    }

    private bool HandleStationInput(InputEvent input, InputRestriction restrictions)
    {
        if (!_navigationEnabled || !_hasApplicationFocus || _network == null ||
            (restrictions & (InputRestriction.BindingCapture | InputRestriction.RequiredAcknowledgement)) != 0) return false;
        var ship = _network.GameWorld.LocalParticipant?.ControlledShip;
        if (ship == null || !ship.ShipRuntime.IsAlive) return false;
        var escape = input.IsActionPressed("MainMenu", true, true);
        if (_boardingMenu != null && escape)
        {
            if (!input.IsEcho()) ReturnToCommunications();
            return true;
        }
        if ((restrictions & InputRestriction.TextEntry) != 0 || HasBlockingWindow) return false;
        if (input.IsActionPressed("Communications", true, true))
        {
            if (input.IsEcho()) return true;
            if (_communications.Dialogue == StationDialogue.WeaponsActive && !ship.ShipRuntime.WeaponSystemsEnabled)
                _communications.Close();
            if (_communications.Visible) _communications.SelectSecond();
            else if (!ship.Docking.ControlsLocked && _sensors?.SelectedTarget?.Station is { Definition.HasHubs: true } station)
                OpenCommunications(ship, station);
            return true;
        }
        if (!_communications.Visible) return false;
        if (escape && !ship.Docking.IsDocked)
        {
            if (!input.IsEcho()) _communications.Close();
            return true;
        }
        if (_communications.Dialogue == StationDialogue.WeaponsActive ||
            !input.IsActionPressed("CommunicationsOption1", true, true)) return false;
        if (!input.IsEcho()) _communications.SelectFirst();
        return true;
    }

    private void OpenCommunications(ShipController ship, SpaceStationInstance station)
    {
        _stationShip = ship;
        var dialogue = ship.ShipRuntime.WeaponSystemsEnabled ? StationDialogue.WeaponsActive :
            ship.Docking.StationId == station.Id ? StationDialogue.Land : StationDialogue.RequestPermission;
        _communications.Open(station.Id, station.Definition.DisplayName, dialogue);
    }

    private void SelectStationAction()
    {
        if (HasBlockingWindow || _network == null || _network.StationRequestPending ||
            _network.GameWorld.LocalParticipant?.ControlledShip is not { } ship || !ship.ShipRuntime.IsAlive) return;
        if (_communications.Dialogue == StationDialogue.Board)
        {
            if (ship.Docking.StationId == _communications.StationId) OpenBoarding(ship);
            return;
        }
        if (ship.Docking.ControlsLocked || _sensors?.SelectedTarget?.Station is not { } selected ||
            selected.Id != _communications.StationId) return;
        if (ContactChanged(ship))
        {
            OpenCommunications(ship, selected);
            return;
        }
        _requestedStationId = _communications.StationId;
        _communications.SetPending();
        var sent = _communications.Dialogue switch
        {
            StationDialogue.PayFine => _network.PayStationFine(_requestedStationId),
            StationDialogue.Land => _network.RequestStationLanding(),
            StationDialogue.RequestPermission => _network.RequestStationPermission(_requestedStationId),
            _ => false
        };
        if (sent || _requestedStationId == 0) return;
        _requestedStationId = 0;
        _communications.SetAnswer("Communications unavailable.");
    }

    private void RequestStationLiftoff()
    {
        if (HasBlockingWindow || _network == null || _network.StationRequestPending ||
            _network.GameWorld.LocalParticipant?.ControlledShip is not { Docking.IsDocked: true } ship ||
            ship.Docking.StationId != _communications.StationId) return;
        _requestedStationId = _communications.StationId;
        _communications.SetPending();
        if (_network.RequestStationLiftoff() || _requestedStationId == 0) return;
        _requestedStationId = 0;
        _communications.SetAnswer("Takeoff unavailable.");
    }

    private void StationRequestFinished(StationDockingResult result)
    {
        var requested = _requestedStationId;
        _requestedStationId = 0;
        var selected = _sensors?.SelectedTarget?.Station;
        if (result == StationDockingResult.Granted && _communications.Dialogue == StationDialogue.Retraction &&
            selected != null && selected.Id == requested)
            _communications.Open(selected.Id, selected.Definition.DisplayName, StationDialogue.Land);
        var answer = result switch
        {
            StationDockingResult.Granted => StationCommunications.ClearanceGranted,
            StationDockingResult.TooFarAway => "Declined - too far away",
            StationDockingResult.NoFreeHubs => "Declined - no free landing hubs",
            StationDockingResult.OutsideHub => "You need to get closer to landing area.",
            StationDockingResult.WeaponsActive => "Deactivate your weapon systems and contact us again. Goodbye.",
            StationDockingResult.InvalidState => "Station interaction unavailable.",
            StationDockingResult.FineDue => "Landing denied. Pay the fine first.",
            StationDockingResult.InsufficientFunds => "Insufficient credits. Landing denied.",
            StationDockingResult.FinePaid => "Fine paid. You may request clearance.",
            _ => ""
        };
        if (requested > 0 && _communications.Visible && !_communications.IsNotice && _communications.StationId == requested)
        {
            if (result == StationDockingResult.WeaponsActive)
            {
                if (_stationShip?.ShipRuntime.WeaponSystemsEnabled == true && selected != null && selected.Id == requested)
                    OpenCommunications(_stationShip, selected);
                else
                {
                    _communications.Close();
                    ShowGameplayFeedback(answer);
                }
            }
            else if (answer.Length != 0)
            {
                var fine = (result is StationDockingResult.FineDue or StationDockingResult.InsufficientFunds) &&
                    selected?.Id == requested ? selected.Definition.LandingFine : 0;
                _communications.SetAnswer(answer, fine);
            }
        }
        else if (answer.Length != 0) ShowGameplayFeedback(answer);
        UpdateStationPresentation();
    }

    private void StationCeaseFire(long stationId)
    {
        if (!_navigationEnabled || _network?.GameWorld.LocalParticipant?.ControlledShip is not { } ship ||
            !ship.ShipRuntime.IsAlive || !_network.GameWorld.TryGetSpaceStation(stationId, out var station)) return;
        _stationShip = ship;
        _communications.Warn(stationId, station.Definition.DisplayName, station.Definition.LandingFine);
        _stationHintState = -1;
        RefreshStationHint();
    }

    private void StationPermissionExpired(long stationId, long reservationId)
    {
        if (!_navigationEnabled || _network?.GameWorld.LocalParticipant?.ControlledShip is not { } ship ||
            ship.Docking.HasPermission || !ship.ShipRuntime.IsAlive) return;
        _stationShip = ship;
        var name = _network.GameWorld.TryGetSpaceStation(stationId, out var station) ? station.Definition.DisplayName : "Station";
        _communications.Open(stationId, name, StationDialogue.Retraction);
        _stationHintState = -1;
        RefreshStationHint();
    }

    private void OpenBoarding(ShipController ship)
    {
        if (_boardingMenu != null || !ship.Docking.IsDocked || _network == null ||
            !_network.GameWorld.TryGetSpaceStation(ship.Docking.StationId, out var station)) return;
        _communications.Close();
        _windowManager.CloseAll();
        var menu = RetainBoardingMenu();
        _boardingMenu = menu;
        _boardingHost!.ProcessMode = ProcessModeEnum.Inherit;
        _boardingHost.Show();
        menu.Bind(ship.InventoryController, station.Definition.DisplayName, _network, station.Id);
        menu.OnMenuClosed += ReturnToCommunications;
        _windowManager.StationBoardingOpen = true;
        BlockingChanged?.Invoke(true);
        InventoryEditAvailabilityChanged?.Invoke(false);
    }

    private void ReturnToCommunications()
    {
        ReleaseBoarding();
        UpdateStationPresentation();
    }

    private void ReleaseBoarding()
    {
        if (_boardingMenu == null) return;
        _boardingMenu.OnMenuClosed -= ReturnToCommunications;
        _boardingMenu.Unbind();
        _boardingMenu = null;
        _boardingHost!.Hide();
        _boardingHost.ProcessMode = ProcessModeEnum.Disabled;
        _windowManager.StationBoardingOpen = false;
        BlockingChanged?.Invoke(_windowManager.HasBlockingWindow);
    }

    private StationBoardingMenu RetainBoardingMenu()
    {
        if (_retainedBoardingMenu != null) return _retainedBoardingMenu;
        var host = new CenterContainer
        {
            Name = "StationBoardingHost", Visible = false,
            MouseFilter = Control.MouseFilterEnum.Stop, ProcessMode = ProcessModeEnum.Disabled
        };
        _boardingHost = host;
        GetNode<Control>("Root").AddChild(host);
        host.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var menu = GD.Load<PackedScene>("res://scenes/ui/menu/game_overlay_menu/station_boarding_menu.tscn").Instantiate<StationBoardingMenu>();
        _retainedBoardingMenu = menu;
        host.AddChild(menu);
        return menu;
    }

    private async Task PrepareBoardingPresentationAsync(IInventoryView inventory, Func<Task> yield)
    {
        var menu = RetainBoardingMenu();
        await menu.PrepareAsync(inventory, yield);
    }

    private void SetBoardingWarmupVisible(bool visible)
    {
        if (_boardingHost != null && _boardingMenu == null) _boardingHost.Visible = visible;
    }

    private void DiscardBoarding()
    {
        ReleaseBoarding();
        if (_boardingHost == null) return;
        _boardingHost.GetParent().RemoveChild(_boardingHost);
        _boardingHost.QueueFree();
        _boardingHost = null;
        _retainedBoardingMenu = null;
    }
}
