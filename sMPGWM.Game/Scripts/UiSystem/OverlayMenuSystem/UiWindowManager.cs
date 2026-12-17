using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.PlayerControllerSystem;
using GameOverlayMenu = sMPGWM.Scripts.UtilitySystem.UiComponents.GameOverlayMenu;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

public partial class UiWindowManager : Control
{
    private static readonly ContextLogger Log = new(nameof(UiWindowManager));

    private static readonly Dictionary<UiWindowId, StringName> MenuActions = CreateMenuActions();
    private readonly HashSet<UiWindowId> _pressedMenuActions = new();
    private (UiWindowId Id, GameOverlayMenu View)? _active;
    private ScrollContainer _scrollContainer = null!;
    private MarginContainer _windowRow = null!;
    private bool _navigationEnabled;
    private Control _modalBlocker = null!;
    private GameOverlayMenu? _inventoryWindow;
    internal bool InventoryPreparationPending { get; set; }
    internal bool StationBoardingOpen { get; set; }
    internal Func<InputEvent, InputRestriction, bool>? StationInput { get; set; }
    internal Func<bool>? CancelGameplayAction { get; set; }

    private bool _requiredMessage;
    internal event Action? MessagesActivated;

    private static Dictionary<UiWindowId, StringName> CreateMenuActions()
    {
        var actions = new Dictionary<UiWindowId, StringName>();
        foreach (var id in Enum.GetValues<UiWindowId>())
            actions.Add(id, new StringName(id.ToString()));
        return actions;
    }

    private void ClearPressedActions() => _pressedMenuActions.Clear();

    internal void Activate(UiWindowId id)
    {
        if (!_navigationEnabled || StationBoardingOpen || InventoryPreparationPending || _requiredMessage) return;
        if (id == UiWindowId.MessageMenu && _active?.Id == id)
        {
            _active.Value.View.ReleaseExternalFocus();
            MessagesActivated?.Invoke();
            return;
        }
        Toggle(id);
    }

    internal void SetRequiredMessage(bool required)
    {
        _requiredMessage = required;
        if (required) Open(UiWindowId.MessageMenu);
        _modalBlocker.Visible = required;
    }

    internal bool HasBlockingWindow => _active.HasValue;
    internal event Action<UiWindowId, GameOverlayMenu>? WindowOpening;
    internal event Action<UiWindowId>? WindowClosed;
    internal event Action<bool>? BlockingChanged;

    public override void _Ready()
    {
        KeyBindingSettings.BindingsChanged += ClearPressedActions;
        MouseFilter = MouseFilterEnum.Ignore;
        _modalBlocker = GetNode<Control>("../../ModalBlocker");
        _scrollContainer = GetNode<ScrollContainer>("WindowScroll");
        _windowRow = GetNode<MarginContainer>("WindowScroll/WindowRow");
    }

    public override void _ExitTree()
    {
        KeyBindingSettings.BindingsChanged -= ClearPressedActions;
        _pressedMenuActions.Clear();
        _requiredMessage = false;
        CloseAll();
    }

    internal void SetNavigationEnabled(bool enabled)
    {
        if (_navigationEnabled == enabled) return;
        _navigationEnabled = enabled;
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Window navigation enabled={enabled}.");
        if (!enabled)
        {
            _pressedMenuActions.Clear();
            SetRequiredMessage(false);
            CloseAll();
            DiscardClosedInventory();
        }
    }

    internal InventoryMenu.InventoryMenu PrepareInventoryWindow()
    {
        var window = _inventoryWindow ??= CreateWindow(UiWindowId.InventoryMenu);
        window.Hide();
        if (window.GetParent() == null) _windowRow.AddChild(window);
        return (InventoryMenu.InventoryMenu)window;
    }

    internal void SetInventoryWarmupVisible(bool visible)
    {
        if (_inventoryWindow == null) return;
        _inventoryWindow.Visible = visible;
        _scrollContainer.Visible = visible || HasBlockingWindow;
    }

    internal void DiscardClosedInventory()
    {
        if (_inventoryWindow == null || _active?.Id == UiWindowId.InventoryMenu) return;
        _windowRow.RemoveChild(_inventoryWindow);
        _inventoryWindow.QueueFree();
        _inventoryWindow = null;
    }

    internal void Open(UiWindowId id)
    {
        if (!_navigationEnabled || StationBoardingOpen) return;
        if (id == UiWindowId.InventoryMenu && InventoryPreparationPending) return;
        if (_requiredMessage && id != UiWindowId.MessageMenu) return;
        if (_active is { } current && current.Id == id && current.View is not SettingsOverlayMenu)
        {
            current.View.ReleaseExternalFocus();
            return;
        }

        var window = id == UiWindowId.InventoryMenu
            ? _inventoryWindow ??= CreateWindow(id)
            : CreateWindow(id);
        SetWindow((id, window));
    }

    internal void Close(UiWindowId id)
    {
        if (_active?.Id == id) CloseAll();
    }

    internal void Toggle(UiWindowId id)
    {
        if (_active?.Id == id && _active.Value.View is not SettingsOverlayMenu) CloseAll();
        else Open(id);
    }

    internal void CloseAll()
    {
        if (!_requiredMessage && _active.HasValue) SetWindow(null);
    }

    private void ShowSettings() => SetWindow((UiWindowId.MainMenu, GameOverlayProvider.CreateSettingsMenu()));

    private void OnCloseRequested()
    {
        if (_active?.View is SettingsOverlayMenu) Open(UiWindowId.MainMenu);
        else CloseAll();
    }

    private void SetWindow((UiWindowId Id, GameOverlayMenu View)? next)
    {
        var previous = _active;
        _active = next;
        if (previous is { } old)
        {
            old.View.OnMenuClosed -= OnCloseRequested;
            if (old.View is MainMenu main) main.SettingsRequested -= ShowSettings;
            old.View.Hide();
            if (old.Id != UiWindowId.InventoryMenu)
            {
                _windowRow.RemoveChild(old.View);
                old.View.QueueFree();
            }
            WindowClosed?.Invoke(old.Id);
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Closed window={old.Id}.");
        }

        _scrollContainer.Visible = next.HasValue;
        if (next is { } current)
        {
            WindowOpening?.Invoke(current.Id, current.View);
            if (current.View is MainMenu main) main.SettingsRequested += ShowSettings;
            current.View.OnMenuClosed += OnCloseRequested;
            if (current.View.GetParent() == null) _windowRow.AddChild(current.View);
            current.View.Show();
            current.View.ReleaseExternalFocus();
            _scrollContainer.ScrollVertical = 0;
            if (Log.IsEnabled(LogLevel.Debug)) Log.Debug($"Opened window={current.Id}.");
        }

        if (previous.HasValue != next.HasValue) BlockingChanged?.Invoke(next.HasValue);
    }

    private InputRestriction InputRestrictions =>
        (_requiredMessage ? InputRestriction.RequiredAcknowledgement : InputRestriction.None) |
        (_active?.View is SettingsOverlayMenu { IsCapturingInput: true }
            ? InputRestriction.BindingCapture : InputRestriction.None) |
        (GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit ? InputRestriction.TextEntry : InputRestriction.None);

    public override void _Input(InputEvent @event)
    {
        if (!_navigationEnabled) return;
        var restrictions = InputRestrictions;
        if ((restrictions & InputRestriction.BindingCapture) != 0) return;
        foreach (var (action, actionName) in MenuActions)
            if (@event.IsActionReleased(actionName)) _pressedMenuActions.Remove(action);

        if (StationInput?.Invoke(@event, restrictions) == true)
        {
            GetViewport().SetInputAsHandled();
            return;
        }

        // Handle Escape before focused buttons or text fields can consume ui_cancel.
        if (@event.IsActionPressed(MenuActions[UiWindowId.MainMenu], true))
        {
            HandleShortcut(@event, UiWindowId.MainMenu, restrictions);
            return;
        }

        if (@event is not InputEventMouseButton { Pressed: true } mouse) return;
        if (mouse.ButtonIndex is not (MouseButton.Left or MouseButton.Right)) return;
        var focused = GetViewport().GuiGetFocusOwner();
        if (focused != null && !focused.GetGlobalRect().HasPoint(mouse.Position))
            focused.ReleaseFocus();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!_navigationEnabled) return;
        foreach (var (action, actionName) in MenuActions)
        {
            if (!@event.IsActionPressed(actionName, true)) continue;
            HandleShortcut(@event, action, InputRestrictions);
            return;
        }
    }

    private void HandleShortcut(InputEvent input, UiWindowId action, InputRestriction restrictions)
    {
        var isMainMenu = action == UiWindowId.MainMenu;
        if (!PlayerInputPolicy.AllowsMenuShortcut(restrictions, isMainMenu))
        {
            if (_requiredMessage) GetViewport().SetInputAsHandled();
            return;
        }
        GetViewport().SetInputAsHandled();
        if (input.IsEcho() || !_pressedMenuActions.Add(action)) return;
        if (isMainMenu)
        {
            if (_active.HasValue)
            {
                CloseAll();
                return;
            }
            if (CancelGameplayAction?.Invoke() == true) return;
        }
        Activate(action);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut)
            _pressedMenuActions.Clear();
    }

    private static GameOverlayMenu CreateWindow(UiWindowId id) => id switch
    {
        UiWindowId.InventoryMenu => GameOverlayProvider.CreateInventoryMenu(),
        UiWindowId.MapMenu => GameOverlayProvider.CreateMapMenu(),
        UiWindowId.MessageMenu => GameOverlayProvider.CreateMessageMenu(),
        UiWindowId.MainMenu => GameOverlayProvider.CreateMainMenu(),
        _ => throw new ArgumentOutOfRangeException(nameof(id), id, null)
    };
}
