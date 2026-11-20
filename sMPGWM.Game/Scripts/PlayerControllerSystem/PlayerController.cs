using System;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.PlayerControllerSystem;

public partial class PlayerController : Node
{
    public PlayerInputPolicy InputPolicy { get; } = new();
    public PlayerSession? Participant { get; private set; }
    public event Action<PlayerSession?>? ParticipantChanged;
    public event Action? ReloadRequested;
    public SensorSystem.ShipSensorController? Sensors { get; set; }
    private int _sensorStep;
    public InputController Input { get; } = new() { Name = "InputController" };
    private UiCanvas _canvas = null!;
    private InventoryEquipmentTransferService _transfer = null!;
    private PlayerActionController _actions = null!;
    private bool _active;
    private bool _authorityReady;
    private bool _shutdown;
    private ShipController? _ship;
    private Camera2D _camera = null!;
    private Node _world = null!;
    private bool _respawnViewSuspended;
    private bool _audio2DEnabled;
    private bool _audio3DEnabled;

    public void SuspendRespawnView()
    {
        if (_respawnViewSuspended) return;
        _respawnViewSuspended = true;
        var viewport = _world.GetViewport();
        _audio2DEnabled = viewport.AudioListenerEnable2D;
        _audio3DEnabled = viewport.AudioListenerEnable3D;
        viewport.AudioListenerEnable2D = false;
        viewport.AudioListenerEnable3D = false;
        _camera.Enabled = false;
    }

    public void ResumeRespawnView()
    {
        if (!_respawnViewSuspended) return;
        _respawnViewSuspended = false;
        var viewport = _world.GetViewport();
        viewport.AudioListenerEnable2D = _audio2DEnabled;
        viewport.AudioListenerEnable3D = _audio3DEnabled;
        _camera.Enabled = true;
        SnapCamera();
    }

    public void Initialize(UiCanvas canvas, InventoryEquipmentTransferService transfer, Action<int> activate, Node world)
    {
        _canvas = canvas; _transfer = transfer; _world = world;
        AddChild(Input);
        Input.SetPointerInputFilter(() => !InputPolicy.CanUseFlightPointerActions(canvas.IsPointerOverInteractiveUi()));
        _actions = new(InputPolicy, activate, () => Input.IsGameplayInputAvailable);
        canvas.OnRequestHotbarAction += _actions.RequestHotbarActivation;
        canvas.BlockingChanged += InputPolicy.SetHasBlockingWindow;
        canvas.InventoryEditAvailabilityChanged += SetInventoryEditing;
        InputPolicy.CanControlPlayerChanged += ApplyAvailability;
        _camera = new Camera2D { Name = "LocalCamera", PositionSmoothingEnabled = true,
            PositionSmoothingSpeed = 5f };
        world.AddChild(_camera);
        InputPolicy.SetHasBlockingWindow(canvas.HasBlockingWindow);
        ApplyAvailability(false);
    }
    public void BindParticipant(PlayerSession participant)
    {
        if (Participant == participant) return;
        if (participant.ControllingPeerId != Multiplayer.GetUniqueId())
            throw new InvalidOperationException("Cannot bind a remote participant.");
        UnbindParticipant();
        SetMultiplayerAuthority(participant.ControllingPeerId);
        _camera.SetMultiplayerAuthority(participant.ControllingPeerId);
        _authorityReady = true;
        Participant = participant;
        ParticipantChanged?.Invoke(participant);
        participant.ControlledShipChanged += ShipChanged;
        ShipChanged(null, participant.ControlledShip);
        ApplyAvailability(InputPolicy.CanControlPlayer);
    }
    public void UnbindParticipant()
    {
        if (_shutdown) return;
        if (Participant != null) Participant.ControlledShipChanged -= ShipChanged;
        ShipChanged(_ship, null);
        Participant = null;
        ParticipantChanged?.Invoke(null);
        Input.SetGameplayInputEnabled(false);
        _authorityReady = false;
    }
    private void ShipChanged(ShipController? previous, ShipController? next)
    {
        if (_ship == next) return;
        if (_ship != null)
        {
            _ship.Teleported -= SnapCamera;
            _ship.Presentation.Presented -= PresentCamera;
            _ship.Presentation.Snapped -= SnapCamera;
            _ship.TreeExiting -= TargetExiting;
            _ship.SetLocalControl(false);
        }
        if (next == null)
        {
            var lastView = _camera.GetScreenCenterPosition();
            _camera.Reparent(_world);
            _camera.GlobalPosition = lastView;
            _camera.ResetSmoothing();
        }
        _ship = next;
        Input.SetGameplayInputEnabled(false);
        if (next != null)
        {
            _camera.Reparent(next);
            _camera.Position = Vector2.Zero;
            _camera.Rotation = 0;
            next.SetLocalControl(true);
            next.Teleported += SnapCamera;
            next.Presentation.Presented += PresentCamera;
            next.Presentation.Snapped += SnapCamera;
            next.TreeExiting += TargetExiting;
            SnapCamera();
        }
        ApplyAvailability(InputPolicy.CanControlPlayer);
    }
    private void TargetExiting() => ShipChanged(_ship, null);
    private void PresentCamera(Vector2 position) => _camera.GlobalPosition = position;
    private void SnapCamera()
    {
        if (_ship == null) return;
        _camera.ResetSmoothing();
        _camera.ForceUpdateScroll();
    }
    public void SampleMovementInput()
    {
        if (_shutdown) return;
        Input.SampleInput();
        if (_ship == null || !_authorityReady || !IsMultiplayerAuthority()) return;
        if (Input.IsGameplayInputAvailable && InputPolicy.IsContextAvailable(InputContext.Flight))
        {
            if (Input.TargetNearestEnemySwitchJustReleased) Sensors?.HandleSelection(false, true);
            else if (Input.TargetEnemySwitchJustReleased) Sensors?.HandleSelection(false, false);
            if (Input.TargetNearestUnhostileSwitchJustReleased) Sensors?.HandleSelection(true, true);
            else if (Input.TargetUnhostileSwitchJustReleased) Sensors?.HandleSelection(true, false);
            if (Input.ReloadWeaponsJustPressed) ReloadRequested?.Invoke();
            var aim = _ship.GetGlobalMousePosition() - _ship.GlobalPosition;
            _ship.SetInput(new(Input.Direction, aim.Angle(), Input.RotateShipButtonPressed && aim.LengthSquared() > 0,
                Input.AfterBurnerPressed, Input.BreakPressed, Input.AutoBreakingEnabled,
                (byte)((Input.PrimaryFirePressed ? 1 : 0) | (Input.SecondaryFirePressed ? 2 : 0)), _ship.Equipment.Revision));
        }
        else
        {
            // Release held actions while preserving the ship's braking/inertia behavior.
            _ship.ClearInput();
        }

    }
    public void UsePredictionCamera(bool enabled) => _camera.PositionSmoothingEnabled = !enabled;
    public override void _PhysicsProcess(double delta)
    {
        if (!_shutdown && (++_sensorStep & 1) == 0) Sensors?.Refresh();
    }
    public void ResetFireInput()
    {
        Input.SetGameplayInputEnabled(false);
        _ship?.ClearInput();
        ApplyAvailability(InputPolicy.CanControlPlayer);
    }
    public void SetSessionActive(bool active)
    {
        _active = active;
        if (!active) SetInventoryEditing(false);
        InputPolicy.SetSessionActive(active);
        _canvas.SetNavigationEnabled(active);
    }
    private void SetInventoryEditing(bool available)
    {
        InputPolicy.SetInventoryInteractionAvailable(available && _active);
        _transfer.RevokeEditSession();
        _canvas.SetInventoryEditSession(InputPolicy.IsContextAvailable(InputContext.InventoryInteraction) ? _transfer.OpenEditSession() : 0UL);
    }
    private void ApplyAvailability(bool enabled)
    {
        if (_shutdown) return;
        Input.SetGameplayInputEnabled(enabled && _authorityReady);
        _canvas.SetGameplayInputEnabled(enabled && _authorityReady);
        if (!enabled) _ship?.ClearInput();
    }
    public void Shutdown()
    {
        if (_shutdown) return;
        ResumeRespawnView();
        UnbindParticipant();
        _shutdown = true;
        ReloadRequested = null;
        InputPolicy.CanControlPlayerChanged -= ApplyAvailability;
        if (_canvas != null)
        {
            _canvas.BlockingChanged -= InputPolicy.SetHasBlockingWindow;
            _canvas.InventoryEditAvailabilityChanged -= SetInventoryEditing;
            if (_actions != null) _canvas.OnRequestHotbarAction -= _actions.RequestHotbarActivation;
        }
        _transfer?.RevokeEditSession();
        if (Input.GetParent() == null) Input.Free();
        if (GodotObject.IsInstanceValid(_camera)) _camera.QueueFree();
    }
    public override void _ExitTree() => Shutdown();
}
