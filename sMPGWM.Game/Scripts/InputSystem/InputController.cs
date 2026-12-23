using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using Godot;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.InputSystem;

public partial class InputController : AbstractSingleton<InputController>
{
    private static readonly ContextLogger Log = new(nameof(InputController));
    public event Action<Vector2>? TargetSelectionRequested;
    public event Action<double>? CameraZoomRequested;
    public event Action<int>? HotbarRequested;
    internal event Action? HotbarReleased;
    private static readonly StringName[] HotbarActions = BuildHotbarActions();
    private (Key Key, MouseButton Mouse)? _pressedButton;
    private (Key Key, MouseButton Mouse)? _heldHotbarButton;
    private static readonly StringName Forwards = "Forwards";
    private static readonly StringName Backwards = "Backwards";
    private static readonly StringName StrafeLeft = "StrafeLeft";
    private static readonly StringName StrafeRight = "StrafeRight";
    private static readonly StringName TargetEnemySwitch = "TargetEnemySwitch";
    private static readonly StringName TargetNearestEnemySwitch = "TargetNearestEnemySwitch";
    private static readonly StringName TargetUnhostileSwitch = "TargetUnhostileSwitch";
    private static readonly StringName TargetNearestUnhostileSwitch = "TargetNearestUnhostileSwitch";

    private static StringName[] BuildHotbarActions()
    {
        var actions = new StringName[ItemSystem.Hotbar.ItemHotbarState.PositionCount];
        for (var index = 0; index < actions.Length; index++) actions[index] = "Hotbar" + (index + 1);
        return actions;
    }

    public Vector2 Direction { get; private set; }
    public bool PrimaryFirePressed { get; private set; }
    public bool SecondaryFirePressed { get; private set; }
    internal byte FireMask => (byte)((PrimaryFirePressed ? 1 : 0) | (SecondaryFirePressed ? 2 : 0));
    internal (byte Mask, Vector2 Position)? FirePress { get; private set; }
    internal bool PointerBlocked { get; private set; }
    public bool ToggleWeaponSystemsJustPressed { get; private set; }
    public bool ActionButtonPressed { get; private set; }
    public bool RotateShipButtonPressed { get; private set; }
    public bool AfterBurnerPressed { get; private set; }
    public bool TargetEnemySwitchJustReleased { get; private set; }
    public bool TargetNearestEnemySwitchJustReleased { get; private set; }
    public bool TargetUnhostileSwitchJustReleased { get; private set; }
    public bool TargetNearestUnhostileSwitchJustReleased { get; private set; }
    public bool AutoBreakingEnabled { get; private set; }
    public bool Braking { get; private set; }

    private readonly ToggleInputMode _enableAutoBreaking = new("EnableAutoBreaking", true);
    private readonly HoldInputMode _primaryFireInput = new("PrimaryFire");
    private readonly HoldInputMode _secondaryFireInput = new("SecondaryFire");
    private readonly HoldInputMode _actionInput = new("Action");
    private readonly HoldInputMode _afterBurnerInput = new("AfterBurner");
    private readonly HoldInputMode _rotateShipInput = new("RotateShip");
    private IInputMode[] _pointerInputs = [];

    private bool _gameplayInputEnabled;
    private bool _wasInputAvailable;
    private bool _movementWaitingForRelease;
    private bool _weaponTogglePending;
    private (byte Mask, Vector2 Position)? _pendingFirePress;
    private Func<bool> _isPointerOverUi = () => false;

    public bool IsGameplayInputAvailable => _gameplayInputEnabled && IsWindowFocused;

    internal void RequireMovementRelease()
    {
        _movementWaitingForRelease = true;
        Direction = Vector2.Zero;
        Braking = false;
    }

    public void SetPointerInputFilter(Func<bool> isPointerOverUi) => _isPointerOverUi = isPointerOverUi;

    private static (Key Key, MouseButton Mouse)? PhysicalButton(InputEvent input) => input switch
    {
        InputEventKey key => (key.PhysicalKeycode != Key.None ? key.PhysicalKeycode : key.Keycode, MouseButton.None),
        InputEventMouseButton mouse => (Key.None, mouse.ButtonIndex),
        _ => null
    };

    internal bool BeginHotbarHold()
    {
        if (_heldHotbarButton.HasValue || !IsGameplayInputAvailable || _pressedButton is not { } button ||
            button.Mouse is >= MouseButton.WheelUp and <= MouseButton.WheelRight) return false;
        _heldHotbarButton = button;
        return true;
    }

    internal void ReleaseHotbarHold()
    {
        if (!_heldHotbarButton.HasValue) return;
        _heldHotbarButton = null;
        HotbarReleased?.Invoke();
    }

    public override void _Input(InputEvent input)
    {
        if (!IsGameplayInputAvailable || PhysicalButton(input) is not { } button) return;
        // Capture the physical input before a focused HUD button can consume it.
        if (input.IsPressed()) _pressedButton = button;
        else
        {
            if (_pressedButton == button) _pressedButton = null;
            if (_heldHotbarButton == button) ReleaseHotbarHold();
        }
        if (input is not InputEventKey) return;
        // Physics samples these actions separately. Keep Tab and Space from also operating focused HUD buttons.
        if ((input.IsAction("ui_focus_next") || input.IsAction("ui_focus_prev") || input.IsAction("ui_accept")) &&
            (input.IsAction(TargetEnemySwitch) || input.IsAction(TargetNearestEnemySwitch) || input.IsAction("AfterBurner")))
            GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (!IsGameplayInputAvailable || !input.IsPressed() || input.IsEcho()) return;
        if (input is InputEventKey or InputEventMouseButton)
        {
            if (input.IsActionPressed("ToggleWeaponSystems", false, true))
            {
                if (input is InputEventMouseButton && _isPointerOverUi()) return;
                _weaponTogglePending = true;
                GetViewport().SetInputAsHandled();
                return;
            }
            for (var index = 0; index < HotbarActions.Length; index++)
            {
                if (!input.IsActionPressed(HotbarActions[index], false, true)) continue;
                _pressedButton = PhysicalButton(input);
                HotbarRequested?.Invoke(index);
                GetViewport().SetInputAsHandled();
                return;
            }
        }
        if (_isPointerOverUi()) return;
        // A short click can finish between two physics samples.
        var fire = _primaryFireInput.IsPress(input) ? 1 : _secondaryFireInput.IsPress(input) ? 2 : 0;
        if (fire != 0)
        {
            var point = input is InputEventMouseButton click ? click.Position : GetViewport().GetMousePosition();
            _pendingFirePress = ((byte)(fire | (_pendingFirePress?.Mask ?? 0)), point);
            return;
        }
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            var steps = wheel.Factor > 0 && double.IsFinite(wheel.Factor) ? wheel.Factor : 1;
            CameraZoomRequested?.Invoke(wheel.ButtonIndex == MouseButton.WheelUp ? steps : -steps);
            GetViewport().SetInputAsHandled();
            return;
        }
        if (!input.IsActionPressed("SelectTarget", false, true)) return;
        var position = input is InputEventMouseButton mouse ? mouse.Position : GetViewport().GetMousePosition();
        TargetSelectionRequested?.Invoke(position);
        GetViewport().SetInputAsHandled();
    }

    protected override void OnReady()
    {
        if (Log.IsEnabled(LogLevel.Debug))
            Log.Debug($"Input initialized: authority={GetMultiplayerAuthority()} peer={(Multiplayer.HasMultiplayerPeer() ? Multiplayer.GetUniqueId() : 0)}.");
        _pointerInputs = [_actionInput, _primaryFireInput, _secondaryFireInput, _rotateShipInput];
        IsWindowFocused = DisplayServer.WindowIsFocused();
        ResetInputState();
    }

    public void SetGameplayInputEnabled(bool enabled)
    {
        if (_gameplayInputEnabled != enabled && Log.IsEnabled(LogLevel.Debug))
            Log.Debug($"Gameplay input availability changed: enabled={enabled} focused={IsWindowFocused}.");
        _gameplayInputEnabled = enabled;
        if (!enabled)
        {
            ResetInputState();
            _wasInputAvailable = false;
        }
    }

    // Sample before the player supplies input to its ship.
    public void SampleInput(bool consumeFirePress = true)
    {
        if (!IsGameplayInputAvailable)
        {
            if (_wasInputAvailable) ResetInputState();
            _wasInputAvailable = false;
            return;
        }

        _wasInputAvailable = true;
        PointerBlocked = _heldHotbarButton?.Mouse == MouseButton.Left || _isPointerOverUi();
        _enableAutoBreaking.Update();
        _afterBurnerInput.Update();
        foreach (var input in _pointerInputs)
        {
            if (PointerBlocked) input.ResetState();
            else input.Update();
        }

        ToggleWeaponSystemsJustPressed = _weaponTogglePending;
        _weaponTogglePending = false;
        var backwards = Input.IsActionPressed(Backwards);
        var forwards = Input.IsActionPressed(Forwards);
        if (_movementWaitingForRelease && !backwards && !forwards &&
            !Input.IsActionPressed(StrafeLeft) && !Input.IsActionPressed(StrafeRight)) _movementWaitingForRelease = false;
        Braking = !_movementWaitingForRelease && backwards && forwards;
        Direction = _movementWaitingForRelease || Braking
            ? Vector2.Zero
            : Input.GetVector(Backwards, Forwards, StrafeLeft, StrafeRight);
        var previousFire = FireMask;
        UpdateInputs();
        // A client can sample local actions on a physics tick without issuing a movement command.
        var pressed = (byte)(FireMask & ~previousFire);
        if (PointerBlocked) _pendingFirePress = null;
        else if (_pendingFirePress == null && pressed != 0)
            _pendingFirePress = (pressed, GetViewport().GetMousePosition());
        FirePress = consumeFirePress ? _pendingFirePress : null;
        if (consumeFirePress) _pendingFirePress = null;
        DetectTargetSwitchPressed();
        if (Log.IsEnabled(LogLevel.Trace))
            Log.Trace($"Input sampled: direction={Direction} primary={PrimaryFirePressed} secondary={SecondaryFirePressed} pointerBlocked={PointerBlocked}.");
    }

    private void UpdateInputs()
    {
        PrimaryFirePressed = _primaryFireInput.IsActive();
        SecondaryFirePressed = _secondaryFireInput.IsActive();
        ActionButtonPressed = _actionInput.IsActive();
        AutoBreakingEnabled = _enableAutoBreaking.IsActive();
        RotateShipButtonPressed = _rotateShipInput.IsActive();
        AfterBurnerPressed = _afterBurnerInput.IsActive();
    }

    // Prefer the nearest action when a modified key also releases its unmodified action.
    private void DetectTargetSwitchPressed()
    {
        TargetNearestEnemySwitchJustReleased = Input.IsActionJustReleased(TargetNearestEnemySwitch);
        TargetEnemySwitchJustReleased = !TargetNearestEnemySwitchJustReleased && Input.IsActionJustReleased(TargetEnemySwitch);
        TargetNearestUnhostileSwitchJustReleased = Input.IsActionJustReleased(TargetNearestUnhostileSwitch);
        TargetUnhostileSwitchJustReleased = !TargetNearestUnhostileSwitchJustReleased && Input.IsActionJustReleased(TargetUnhostileSwitch);
    }

    private void ResetInputState()
    {
        _pressedButton = null;
        ReleaseHotbarHold();
        _afterBurnerInput.ResetState();
        foreach (var input in _pointerInputs) input.ResetState();

        Direction = Vector2.Zero;
        Braking = false;
        _weaponTogglePending = false;
        _pendingFirePress = FirePress = null;
        PointerBlocked = true;
        ToggleWeaponSystemsJustPressed = false;
        TargetEnemySwitchJustReleased = false;
        TargetNearestEnemySwitchJustReleased = false;
        TargetUnhostileSwitchJustReleased = false;
        TargetNearestUnhostileSwitchJustReleased = false;
        UpdateInputs();
    }

    public static bool IsWindowFocused { get; private set; } = true;

    public override void _Notification(int what)
    {
        var lostFocus = what == NotificationWMWindowFocusOut || what == NotificationApplicationFocusOut;
        if (lostFocus || what == NotificationWMWindowFocusIn || what == NotificationApplicationFocusIn)
        {
            IsWindowFocused = !lostFocus && DisplayServer.WindowIsFocused();
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Window focus changed: focused={IsWindowFocused}.");
            if (!IsWindowFocused)
            {
                ResetInputState();
                _wasInputAvailable = false;
            }
        }
    }
}
