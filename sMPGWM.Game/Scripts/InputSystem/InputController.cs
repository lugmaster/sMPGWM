using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.UtilitySystem;

namespace sMPGWM.Scripts.InputSystem;

public partial class InputController : AbstractSingleton<InputController>
{
    private static readonly ContextLogger Log = new(nameof(InputController));
    public event Action<Vector2>? TargetSelectionRequested;
    public event Action<int>? HotbarRequested;
    private static readonly StringName[] HotbarActions = BuildHotbarActions();

    private static StringName[] BuildHotbarActions()
    {
        var actions = new StringName[ItemSystem.Hotbar.ItemHotbarState.PositionCount];
        for (var index = 0; index < actions.Length; index++) actions[index] = "Hotbar" + (index + 1);
        return actions;
    }
    public Vector2 Direction { get; private set; } = Vector2.Zero;
    
    public bool PrimaryFirePressed { get; private set; }
    public bool SecondaryFirePressed { get; private set; }
    public bool ReloadWeaponsJustPressed { get; private set; }
    private bool _reloadWasHeld;
    public bool ActionButtonPressed { get; private set; }
    public bool RotateShipButtonPressed { get; private set; }
    public bool MainMenuJustPressed { get; private set; }
    public bool InventoryMenuJustPressed { get; private set; }
    public bool MapMenuJustPressed { get; private set; }
    public bool AfterBurnerPressed { get; private set; }
    public bool TargetEnemySwitchJustReleased { get; private set; }
    public bool TargetNearestEnemySwitchJustReleased { get; private set; }
    public bool TargetUnhostileSwitchJustReleased { get; private set; }
    public bool TargetNearestUnhostileSwitchJustReleased { get; private set; }
    public bool AutoBreakingEnabled { get; private set; }
    public bool BreakPressed { get; private set; }
    
    
    private readonly ToggleInputMode _enableAutoBreaking = new("EnableAutoBreaking", true);
    private readonly HoldInputMode _primaryFireInput = new("PrimaryFire");
    private readonly HoldInputMode _secondaryFireInput = new("SecondaryFire");
    private readonly HoldInputMode _reloadInput = new("ReloadWeapons");
    private readonly HoldInputMode _actionInput = new("Action");
    private readonly HoldInputMode _afterBurnerInput = new("AfterBurner");
    private readonly HoldInputMode _rotateShipInput = new("RotateShip");
    private readonly HoldInputMode _breakInput = new("Break");
    private readonly List<IInputMode> _inputModes = [];
    
    private bool _gameplayInputEnabled;
    private bool _wasInputAvailable;
    private bool _movementWaitingForRelease;
    private Func<bool> _isPointerOverUi = () => false;

    public bool IsGameplayInputAvailable => _gameplayInputEnabled && IsWindowFocused;

    internal void RequireMovementRelease()
    {
        _movementWaitingForRelease = true;
        Direction = Vector2.Zero;
    }

    public void SetPointerInputFilter(Func<bool> isPointerOverUi) => _isPointerOverUi = isPointerOverUi;

    public override void _UnhandledInput(InputEvent input)
    {
        if (!IsGameplayInputAvailable || !input.IsPressed() || input.IsEcho()) return;
        if (input is InputEventKey or InputEventMouseButton)
        {
            for (var index = 0; index < HotbarActions.Length; index++)
            {
                if (!input.IsActionPressed(HotbarActions[index], false, true)) continue;
                HotbarRequested?.Invoke(index);
                GetViewport().SetInputAsHandled();
                return;
            }
        }
        if (_isPointerOverUi() ||
            !input.IsActionPressed("SelectTarget", false, true)) return;
        var position = input is InputEventMouseButton mouse ? mouse.Position : GetViewport().GetMousePosition();
        TargetSelectionRequested?.Invoke(position);
        GetViewport().SetInputAsHandled();
    }

    protected override void OnReady()
    {
        if (Log.IsEnabled(LogLevel.Debug))
            Log.Debug($"Input initialized: authority={GetMultiplayerAuthority()} peer={(Multiplayer.HasMultiplayerPeer() ? Multiplayer.GetUniqueId() : 0)}.");
        _inputModes.Add(_enableAutoBreaking);
        _inputModes.Add(_actionInput);
        _inputModes.Add(_primaryFireInput);
        _inputModes.Add(_secondaryFireInput);
        _inputModes.Add(_reloadInput);
        _inputModes.Add(_rotateShipInput);
        _inputModes.Add(_afterBurnerInput);
        _inputModes.Add(_breakInput);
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

    // Sample once per local physics tick, before the player supplies input to its ship.
    public void SampleInput()
    {
        if (!IsGameplayInputAvailable)
        {
            if (_wasInputAvailable) ResetInputState();
            _wasInputAvailable = false;
            return;
        }

        _wasInputAvailable = true;
        var pointerBlocked = _isPointerOverUi();
        for (var index = 0; index < _inputModes.Count; index++)
        {
            if (pointerBlocked && (_inputModes[index] == _actionInput ||
                                   _inputModes[index] == _primaryFireInput ||
                                   _inputModes[index] == _secondaryFireInput || _inputModes[index] == _reloadInput ||
                                   _inputModes[index] == _rotateShipInput))
            {
                _inputModes[index].ResetState();
                continue;
            }
            _inputModes[index].Update();
        }

        if (_movementWaitingForRelease && !Input.IsActionPressed("Backwards") && !Input.IsActionPressed("Forwards") &&
            !Input.IsActionPressed("StrafeLeft") && !Input.IsActionPressed("StrafeRight")) _movementWaitingForRelease = false;
        Direction = _movementWaitingForRelease ? Vector2.Zero : Input.GetVector("Backwards", "Forwards", "StrafeLeft", "StrafeRight");
        UpdateInputs();
        DetectTargetSwitchPressed();
        if (Log.IsEnabled(LogLevel.Trace))
            Log.Trace($"Input sampled: direction={Direction} primary={PrimaryFirePressed} secondary={SecondaryFirePressed} pointerBlocked={pointerBlocked}.");
    }

    private void UpdateInputs()
    {
        PrimaryFirePressed = _primaryFireInput.IsActive();
        SecondaryFirePressed = _secondaryFireInput.IsActive();
        var reloadHeld = _reloadInput.IsActive();
        ReloadWeaponsJustPressed = reloadHeld && !_reloadWasHeld;
        _reloadWasHeld = reloadHeld;
        ActionButtonPressed = _actionInput.IsActive();
        AutoBreakingEnabled = _enableAutoBreaking.IsActive();
        RotateShipButtonPressed = _rotateShipInput.IsActive();
        AfterBurnerPressed = _afterBurnerInput.IsActive();
        BreakPressed = _breakInput.IsActive();
    }

    // Prefer the nearest action when a modified key also releases its unmodified action.
    private void DetectTargetSwitchPressed()
    {
        TargetNearestEnemySwitchJustReleased = Input.IsActionJustReleased("TargetNearestEnemySwitch");
        TargetEnemySwitchJustReleased = !TargetNearestEnemySwitchJustReleased && Input.IsActionJustReleased("TargetEnemySwitch");
        TargetNearestUnhostileSwitchJustReleased = Input.IsActionJustReleased("TargetNearestUnhostileSwitch");
        TargetUnhostileSwitchJustReleased = !TargetNearestUnhostileSwitchJustReleased && Input.IsActionJustReleased("TargetUnhostileSwitch");
    }

    private void ResetInputState()
    {
        for (var i = 0; i < _inputModes.Count; i++)
        {
            // Automatic braking is a persistent setting, not a held input.
            if (_inputModes[i] != _enableAutoBreaking) _inputModes[i].ResetState();
        }

        Direction = Vector2.Zero;
        TargetEnemySwitchJustReleased = false;
        TargetNearestEnemySwitchJustReleased = false;
        TargetUnhostileSwitchJustReleased = false;
        TargetNearestUnhostileSwitchJustReleased = false;
        UpdateInputs();
    }
    
    public static bool IsWindowFocused { get; private set; } = true;


    public override void _Notification(int what)
    {
        const int notificationWmFocusIn = 1004;
        const int notificationWmFocusOut = 1005;

        if (what is notificationWmFocusIn or notificationWmFocusOut)
        {
            IsWindowFocused = DisplayServer.WindowIsFocused();
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Window focus changed: focused={IsWindowFocused}.");
            if (!IsWindowFocused)
            {
                ResetInputState();
                _wasInputAvailable = false;
            }
        }
    }
}
