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
        _communications.PermissionRequested += RequestStationPermission;
        _communications.FinePaymentRequested += PayStationFine;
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
            _communications.PermissionRequested -= RequestStationPermission;
            _communications.FinePaymentRequested -= PayStationFine;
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
            if (_communications.Visible || _boardingMenu != null) CloseStationPresentation();
            return;
        }
        if (_boardingMenu != null && !ship.Docking.IsDocked) ReleaseBoarding();
        if (_communications.Visible && _communications.IsRetraction && ship.Docking.HasPermission) _communications.Close();
        if (_communications.Visible && !_communications.IsNotice &&
            (_sensors?.SelectedTarget?.Station?.Id != _communications.StationId || ship.Docking.ControlsLocked))
            _communications.Close();
        var hint = ship.Docking.IsDocked ? 3 : ship.Docking.ControlsLocked ? 2 : ship.Docking.HasPermission ? 1 :
            _sensors?.SelectedTarget?.Station?.Definition.HasHubs == true ? 0 : -1;
        if (hint == _stationHintState) return;
        _stationHintState = hint;
        RefreshStationHint();
    }

    private void RefreshStationHint()
    {
        if (_stationHint == null) return;
        _stationHint.Text = _stationHintState switch
        {
            0 => StationInputBindings.Label("Communications") + ": Communications",
            1 => StationInputBindings.Label("LandStation") + ": Land at assigned hub",
            2 => "Landing...",
            3 => StationInputBindings.Label("BoardStation") + ": Board  |  " + StationInputBindings.Label("LiftOff") + ": Lift Off",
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
        var editing = (restrictions & InputRestriction.TextEntry) != 0;
        if (_boardingMenu != null && escape)
        {
            if (!input.IsEcho()) RequestStationLiftoff();
            return true;
        }
        if (editing) return false;
        if (_communications.Visible && !HasBlockingWindow)
        {
            if (input.IsActionPressed("CommunicationsOption1", true, true))
            {
                if (!input.IsEcho()) _communications.SelectFirst();
                return true;
            }
            if (!_communications.IsRetraction &&
                (input.IsActionPressed("CommunicationsOption2", true, true) || escape || input.IsActionPressed("Communications", true, true)))
            {
                if (!input.IsEcho()) _communications.Close();
                return true;
            }
        }
        if (ship.Docking.IsDocked)
        {
            if (input.IsActionPressed("LiftOff", true, true) && (_boardingMenu != null || !HasBlockingWindow))
            {
                if (!input.IsEcho()) RequestStationLiftoff();
                return true;
            }
            if (input.IsActionPressed("BoardStation", true, true) && !HasBlockingWindow)
            {
                if (!input.IsEcho()) OpenBoarding(ship);
                return true;
            }
            return false;
        }
        if (ship.Docking.ControlsLocked || HasBlockingWindow) return false;
        if (input.IsActionPressed("LandStation", true, true))
        {
            if (!input.IsEcho() && !_network.StationRequestPending)
            {
                _requestedStationId = 0;
                if (!_network.RequestStationLanding()) ShowGameplayFeedback("Landing unavailable.");
            }
            return true;
        }
        if (input.IsActionPressed("Communications", true, true))
        {
            if (!input.IsEcho() && !_communications.IsRetraction && _sensors?.SelectedTarget?.Station is { Definition.HasHubs: true } station)
                _communications.Open(station.Id, station.Definition.DisplayName);
            return true;
        }
        return false;
    }

    private void RequestStationPermission() => SendStationRequest(false);
    private void PayStationFine() => SendStationRequest(true);

    private void SendStationRequest(bool payFine)
    {
        if (_network == null || _network.StationRequestPending || _communications.IsNotice || !_communications.Visible) return;
        _requestedStationId = _communications.StationId;
        _communications.SetPending();
        var sent = payFine ? _network.PayStationFine(_requestedStationId) : _network.RequestStationPermission(_requestedStationId);
        if (sent) return;
        _requestedStationId = 0;
        _communications.SetAnswer("Communications unavailable.");
    }

    private void RequestStationLiftoff()
    {
        if (_network == null || _network.StationRequestPending) return;
        _requestedStationId = 0;
        if (_network.RequestStationLiftoff()) ReleaseBoarding();
        else ShowGameplayFeedback("Liftoff unavailable.");
    }

    private void StationRequestFinished(StationDockingResult result)
    {
        if (result == StationDockingResult.Granted && _communications.IsRetraction &&
            _sensors?.SelectedTarget?.Station is { } selected && selected.Id == _requestedStationId)
            _communications.Open(selected.Id, selected.Definition.DisplayName);
        var answer = result switch
        {
            StationDockingResult.Granted => "Granted",
            StationDockingResult.TooFarAway => "Declined - too far away",
            StationDockingResult.NoFreeHubs => "Declined - no free landing hubs",
            StationDockingResult.OutsideHub => "Move above your assigned landing hub.",
            StationDockingResult.InvalidState => "Station interaction unavailable.",
            StationDockingResult.FineDue => "Landing denied. Pay the fine first.",
            StationDockingResult.InsufficientFunds => "Insufficient credits. Landing denied.",
            StationDockingResult.FinePaid => "Fine paid. You may request clearance.",
            _ => ""
        };
        if (_requestedStationId > 0 && _communications.Visible && !_communications.IsNotice &&
            _communications.StationId == _requestedStationId)
        {
            var fine = (result is StationDockingResult.FineDue or StationDockingResult.InsufficientFunds) &&
                _network != null && _network.GameWorld.TryGetSpaceStation(_requestedStationId, out var station)
                ? station.Definition.LandingFine : 0;
            _communications.SetAnswer(answer, fine);
        }
        else if (answer.Length != 0) ShowGameplayFeedback(answer);
        _requestedStationId = 0;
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
        _communications.Retract(stationId, name);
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
        menu.OnMenuClosed += RequestStationLiftoff;
        _windowManager.StationBoardingOpen = true;
        BlockingChanged?.Invoke(true);
        InventoryEditAvailabilityChanged?.Invoke(false);
    }

    private void ReleaseBoarding()
    {
        if (_boardingMenu == null) return;
        _boardingMenu.OnMenuClosed -= RequestStationLiftoff;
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
