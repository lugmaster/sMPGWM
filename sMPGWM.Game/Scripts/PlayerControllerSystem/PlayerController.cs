using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Scripts.PlayerControllerSystem;

public partial class PlayerController : Node
{
    private static readonly ContextLogger Log = new(nameof(PlayerController));
    private const double CameraZoomStep = .02;

    public PlayerInputPolicy PlayerInputPolicy { get; } = new();
    public PlayerSession? PlayerSession { get; private set; }
    public event Action<PlayerSession?>? ParticipantChanged;
    public event Action? WeaponSystemsToggleRequested;
    public SensorSystem.ShipSensorController? ShipSensorController { get; set; }
    private int _sensorStep;
    public InputController InputController { get; } = new() { Name = "InputController" };
    private UiCanvas _canvas = null!;
    private InventoryEquipmentTransferService _transfer = null!;
    private PlayerActionController _actions = null!;
    private bool _active;
    private bool _authorityReady;
    private bool _shutdown;
    private ShipController? _ship;
    private Camera2D _camera = null!;
    private double _cameraZoom;
    private VerticalCameraLookAhead _lookAhead;
    private Node _world = null!;
    private bool _respawnViewSuspended;
    private bool _audio2DEnabled;
    private bool _audio3DEnabled;
    private bool _dockingInputLocked;
    private bool _weaponsEnabled;
    private (byte Mask, Vector2 Point)? _pendingFire;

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
        AddChild(InputController);
        InputController.SetPointerInputFilter(() => !PlayerInputPolicy.CanUseFlightPointerActions(canvas.IsPointerOverInteractiveUi()));
        InputController.TargetSelectionRequested += SelectTarget;
        InputController.CameraZoomRequested += ZoomCamera;
        _actions = new(PlayerInputPolicy, activate, () => InputController.IsGameplayInputAvailable);
        InputController.HotbarRequested += _actions.RequestHotbarActivation;
        canvas.OnRequestHotbarAction += _actions.RequestHotbarActivation;
        canvas.BlockingChanged += PlayerInputPolicy.SetHasBlockingWindow;
        canvas.InventoryEditAvailabilityChanged += SetInventoryEditing;
        canvas.InventoryPreparationChanged += PlayerInputPolicy.SetPresentationPreparing;
        PlayerInputPolicy.CanControlPlayerChanged += ApplyAvailability;
        _cameraZoom = GameConfig.DefaultCameraZoom;
        _camera = new Camera2D { Name = "LocalCamera", PositionSmoothingEnabled = true,
            PositionSmoothingSpeed = 5f, Zoom = Vector2.One * (float)_cameraZoom };
        world.AddChild(_camera);
        PlayerInputPolicy.SetHasBlockingWindow(canvas.HasBlockingWindow);
        ApplyAvailability(false);
    }
    public void BindParticipant(PlayerSession participant)
    {
        if (PlayerSession == participant) return;
        if (participant.ControllingPeerId != Multiplayer.GetUniqueId())
            throw new InvalidOperationException("Cannot bind a remote participant.");
        UnbindParticipant();
        SetMultiplayerAuthority(participant.ControllingPeerId);
        _camera.SetMultiplayerAuthority(participant.ControllingPeerId);
        _authorityReady = true;
        PlayerSession = participant;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Bound local participant: peer={participant.ControllingPeerId}, generation={participant.ControlGeneration}.");
        ParticipantChanged?.Invoke(participant);
        participant.ControlledShipChanged += ShipChanged;
        ShipChanged(null, participant.ControlledShip);
        ApplyAvailability(PlayerInputPolicy.CanControlPlayer);
    }
    public void UnbindParticipant()
    {
        if (_shutdown) return;
        if (PlayerSession != null) PlayerSession.ControlledShipChanged -= ShipChanged;
        ShipChanged(_ship, null);
        PlayerSession = null;
        ParticipantChanged?.Invoke(null);
        InputController.SetGameplayInputEnabled(false);
        _authorityReady = false;
    }
    private void ShipChanged(ShipController? previous, ShipController? next)
    {
        if (_ship == next) return;
        if (_ship != null)
        {
            _ship.Teleported -= SnapCamera;
            _ship.ShipPresentation.Presented -= PresentCamera;
            _ship.ShipPresentation.Snapped -= SnapCamera;
            _ship.TreeExiting -= TargetExiting;
            _ship.SetLocalControl(false);
        }
        if (next == null)
        {
            var lastView = _camera.GetScreenCenterPosition();
            _camera.Offset = Vector2.Zero;
            _camera.Reparent(_world);
            _camera.GlobalPosition = lastView;
            _camera.ResetSmoothing();
        }
        _ship = next;
        _weaponsEnabled = next?.ShipRuntime.WeaponSystemsEnabled == true;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Controlled ship changed: previous={previous?.EntityId}, next={next?.EntityId}.");
        InputController.SetGameplayInputEnabled(false);
        if (next != null)
        {
            _camera.Reparent(next);
            _camera.Position = Vector2.Zero;
            _camera.Rotation = 0;
            next.SetLocalControl(true);
            next.Teleported += SnapCamera;
            next.ShipPresentation.Presented += PresentCamera;
            next.ShipPresentation.Snapped += SnapCamera;
            next.TreeExiting += TargetExiting;
            SnapCamera();
        }
        ApplyAvailability(PlayerInputPolicy.CanControlPlayer);
    }
    private void TargetExiting() => ShipChanged(_ship, null);
    private void SelectTarget(Vector2 viewportPosition)
    {
        if (_shutdown || _ship == null || !_authorityReady || !IsMultiplayerAuthority()) return;
        ShipSensorController?.SelectAt(_ship.GetCanvasTransform().AffineInverse() * viewportPosition);
    }
    private void ZoomCamera(double steps)
    {
        if (_shutdown || _ship == null || !_authorityReady || !IsMultiplayerAuthority() || !_camera.Enabled) return;
        _cameraZoom = Math.Clamp(_cameraZoom + steps * CameraZoomStep, GameConfig.MinCameraZoom, GameConfig.MaxCameraZoom);
        var zoom = (float)_cameraZoom;
        if (_camera.Zoom.X == zoom) return;
        _camera.Zoom = Vector2.One * zoom;
        ApplyCameraOffset();
        _canvas.ShowCameraZoom(zoom);
    }

    private void ApplyCameraOffset()
    {
        var height = _camera.GetViewportRect().Size.Y / _camera.Zoom.Y;
        var offset = new Vector2(0, _lookAhead.Blend * GameConfig.CameraVerticalOffsetFraction * height);
        if (_camera.Offset != offset) _camera.Offset = offset;
    }

    private void PresentCamera(Vector2 position) => _camera.GlobalPosition = position;
    private void SnapCamera()
    {
        if (_ship == null) return;
        _pendingFire = null;
        _lookAhead = default;
        _camera.Offset = Vector2.Zero;
        _camera.ResetSmoothing();
        _camera.ForceUpdateScroll();
    }

    private byte SampleFire(ShipController ship, ref Vector2 cursor)
    {
        if (!_weaponsEnabled || ship.ShipRuntime.IsBlocking || InputController.PointerBlocked)
        {
            _pendingFire = null;
            return 0;
        }

        var press = InputController.FirePress;
        var assigned = ship.EquipmentController.EquipmentSnapshot.WeaponGroupConfiguration.AssignedGroups;
        var fire = (byte)((InputController.FireMask | (press?.Mask ?? 0)) & assigned);
        if (InputController.RotateShipButtonPressed) _pendingFire = null;
        else if (press is { } click && (click.Mask & assigned) != 0)
            _pendingFire = ((byte)(click.Mask & assigned), ship.GetCanvasTransform().AffineInverse() * click.Position);
        else if (_pendingFire.HasValue && (!ship.ShipInputState.AlignBeforeFire || ship.WeaponInput.FireMask != 0 ||
                 !ship.MovementEnabled || ship.ShipInputState.WeaponRevision != ship.EquipmentController.Revision))
            _pendingFire = null;

        // Keep the first click fixed in world space until the turn finishes, even after release.
        if (_pendingFire is { } pending)
        {
            cursor = pending.Point;
            fire |= pending.Mask;
        }
        if (fire == 0 || ShipSensorController?.IsProtectedAt(cursor) != true) return fire;
        _pendingFire = null;
        return 0;
    }

    public void SampleMovementInput(Func<string, int> entityIndex, bool hasMovementStep = true)
    {
        if (_shutdown) return;
        var dockingLocked = _ship?.Docking.ControlsLocked == true;
        if (_dockingInputLocked && !dockingLocked) InputController.RequireMovementRelease();
        _dockingInputLocked = dockingLocked;
        PlayerInputPolicy.SetDockingState(dockingLocked, _ship?.Docking.IsDocked == true);
        InputController.SampleInput(consumeFirePress: hasMovementStep);
        if (_ship == null || !_authorityReady || !IsMultiplayerAuthority()) return;
        if (_weaponsEnabled != _ship.ShipRuntime.WeaponSystemsEnabled)
        {
            _weaponsEnabled = _ship.ShipRuntime.WeaponSystemsEnabled;
            _canvas.ShowGameplayFeedback(_weaponsEnabled ? "Weapon systems activated" : "Weapon systems deactivated");
        }
        var cameraAim = Vector2.Zero;
        if (InputController.IsGameplayInputAvailable && PlayerInputPolicy.IsContextAvailable(InputContext.Flight))
        {
            if (InputController.TargetNearestEnemySwitchJustReleased) ShipSensorController?.HandleSelection(false, true);
            else if (InputController.TargetEnemySwitchJustReleased) ShipSensorController?.HandleSelection(false, false);
            if (InputController.TargetNearestUnhostileSwitchJustReleased) ShipSensorController?.HandleSelection(true, true);
            else if (InputController.TargetUnhostileSwitchJustReleased) ShipSensorController?.HandleSelection(true, false);
            if (InputController.ToggleWeaponSystemsJustPressed) WeaponSystemsToggleRequested?.Invoke();
            if (!hasMovementStep) return;
            var cursor = _ship.GetGlobalMousePosition();
            var fire = SampleFire(_ship, ref cursor);
            var aim = cursor - _ship.GlobalPosition;
            var hasAim = (InputController.RotateShipButtonPressed || fire != 0) && aim.LengthSquared() > 0;
            var selection = fire != 0 ? ShipSensorController?.SelectedTarget : null;
            var selectedFaction = selection?.Ship?.ShipRuntime.FactionId ?? selection?.Station?.Definition.FactionId;
            if (selectedFaction.HasValue && !_ship.ShipRuntime.AllowedWeaponTargets().Allows(
                    _ship.ShipRuntime.FactionId, selectedFaction.Value, false)) selection = null;
            _ship.SetInput(new(InputController.Direction, aim.Angle(), hasAim,
                InputController.AfterBurnerPressed, InputController.Braking, InputController.AutoBreakingEnabled,
                fire, _ship.EquipmentController.Revision)
                {
                    AlignBeforeFire = hasAim && !InputController.RotateShipButtonPressed,
                    WeaponTarget = selection?.Ship is { } target ? entityIndex(target.EntityId) : -selection?.Station?.Id ?? 0
                });
            cameraAim = hasAim && InputController.RotateShipButtonPressed ? aim : _ship.GlobalTransform.X;
        }
        else
        {
            // Release held actions while preserving the ship's braking/inertia behavior.
            _pendingFire = null;
            _ship.ClearInput();
        }

        if (_camera.Enabled)
        {
            _lookAhead.Step(cameraAim.Normalized().Y);
            ApplyCameraOffset();
        }
    }
    public void UsePredictionCamera(bool enabled) => _camera.PositionSmoothingEnabled = !enabled;
    public override void _PhysicsProcess(double delta)
    {
        if (!_shutdown && (++_sensorStep & 1) == 0) ShipSensorController?.Refresh();
    }
    public void ResetFireInput()
    {
        InputController.SetGameplayInputEnabled(false);
        _ship?.ClearInput();
        ApplyAvailability(PlayerInputPolicy.CanControlPlayer);
    }
    public void SetSessionActive(bool active)
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Session input active={active}.");
        _active = active;
        if (!active) SetInventoryEditing(false);
        PlayerInputPolicy.SetSessionActive(active);
        _canvas.SetNavigationEnabled(active);
    }
    private void SetInventoryEditing(bool available)
    {
        PlayerInputPolicy.SetInventoryInteractionAvailable(available && _active);
        _transfer.RevokeEditSession();
        _canvas.SetInventoryEditSession(PlayerInputPolicy.IsContextAvailable(InputContext.InventoryInteraction) ? _transfer.OpenEditSession() : 0UL);
    }
    private void ApplyAvailability(bool enabled)
    {
        if (_shutdown) return;
        InputController.SetGameplayInputEnabled(enabled && _authorityReady);
        _canvas.SetGameplayInputEnabled(enabled && _authorityReady);
        if (!enabled) _ship?.ClearInput();
    }
    public void Shutdown()
    {
        if (_shutdown) return;
        ResumeRespawnView();
        UnbindParticipant();
        _shutdown = true;
        WeaponSystemsToggleRequested = null;
        if (_actions != null) InputController.HotbarRequested -= _actions.RequestHotbarActivation;
        InputController.TargetSelectionRequested -= SelectTarget;
        InputController.CameraZoomRequested -= ZoomCamera;
        PlayerInputPolicy.CanControlPlayerChanged -= ApplyAvailability;
        if (_canvas != null)
        {
            _canvas.BlockingChanged -= PlayerInputPolicy.SetHasBlockingWindow;
            _canvas.InventoryEditAvailabilityChanged -= SetInventoryEditing;
            _canvas.InventoryPreparationChanged -= PlayerInputPolicy.SetPresentationPreparing;
            if (_actions != null) _canvas.OnRequestHotbarAction -= _actions.RequestHotbarActivation;
        }
        _transfer?.RevokeEditSession();
        if (InputController.GetParent() == null) InputController.Free();
        if (GodotObject.IsInstanceValid(_camera)) _camera.QueueFree();
    }
    public override void _ExitTree() => Shutdown();
}
