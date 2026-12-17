using System;
using Godot;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using ClickableIcon = sMPGWM.Scripts.UtilitySystem.UiComponents.ClickableIcon;
using NotificationIcon = sMPGWM.Scripts.UtilitySystem.UiComponents.NotificationIcon;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class MenuToolbarControl : PanelContainer
{
    private const double HoverDelay = .3;
    private const double CloseDelay = .15;
    private const float SlideDuration = .14f;

    internal event Action<UiWindowId>? MenuRequested;
    private Control _reveal = null!;
    private HBoxContainer _buttons = null!;
    private bool _hovered;
    private double _delay;
    private float _openAmount;
    private NotificationIcon _messages = null!;
    private bool _navigationEnabled;
    private int _unreadCount;

    public override void _Ready()
    {
        _reveal = GetNode<Control>("%Reveal");
        _buttons = GetNode<HBoxContainer>("%MenuButtonContainer");
        SetProcess(false);
        Configure("InventoryButton", UiWindowId.InventoryMenu, "Inventory", IconsOne.Travel.BackpackBagSchool);
        Configure("MapButton", UiWindowId.MapMenu, "Map", IconsOne.MapMarkers.TravelMapFolded);
        Configure("MainMenuButton", UiWindowId.MainMenu, "Main Menu", IconsOne.Controller.ButtonsMenuOptionsSettings);
        _messages = GetNode<NotificationIcon>("%NotificationIcon");
        _messages.Pressed += RequestMessages;
        PresentNotification(NotificationKind.UnreadMessages, 0);
        SetNavigationEnabled(_navigationEnabled);
        sMPGWM.Scripts.InputSystem.KeyBindingSettings.BindingsChanged += RefreshTooltips;
    }

    private void RefreshTooltips()
    {
        RefreshTooltip("InventoryButton", UiWindowId.InventoryMenu, "Inventory");
        RefreshTooltip("MapButton", UiWindowId.MapMenu, "Map");
        RefreshTooltip("MainMenuButton", UiWindowId.MainMenu, "Main Menu");
        PresentNotification(NotificationKind.UnreadMessages, _unreadCount);
    }

    private void RefreshTooltip(string node, UiWindowId id, string title)
    {
        var button = _buttons.GetNode<ClickableIcon>(node);
        button.SetDisplay(button.IconTexture, new IconDisplayData(Tooltip(id, title)));
    }

    public override void _Notification(int what)
    {
        if (!IsNodeReady()) return;
        switch ((long)what)
        {
            case NotificationMouseEnter when _navigationEnabled:
                _hovered = true;
                _delay = _openAmount == 0 ? HoverDelay : 0;
                SetProcess(true);
                break;
            case NotificationMouseExit:
                _hovered = false;
                _delay = CloseDelay;
                SetProcess(_openAmount > 0);
                break;
            case NotificationVisibilityChanged when !IsVisibleInTree():
            case NotificationApplicationFocusOut:
            case NotificationWMWindowFocusOut:
                Collapse();
                break;
        }
    }

    public override void _Process(double delta)
    {
        _delay -= delta;
        if (_delay > 0) return;
        var target = _hovered ? 1f : 0f;
        _openAmount = Mathf.MoveToward(_openAmount, target, (float)delta / SlideDuration);
        _reveal.Visible = _openAmount > 0;
        var size = _buttons.GetCombinedMinimumSize();
        size.X = Mathf.Round(size.X * Mathf.SmoothStep(0, 1, _openAmount));
        _reveal.CustomMinimumSize = size;
        if (_openAmount == target) SetProcess(false);
    }

    private void Collapse()
    {
        SetProcess(false);
        _hovered = false;
        _openAmount = 0;
        _reveal.Hide();
        _reveal.CustomMinimumSize = Vector2.Zero;
    }

    private void Configure(string node, UiWindowId id, string title, IconDefinition icon)
    {
        var button = _buttons.GetNode<ClickableIcon>(node);
        button.IconSize = IconSize.Medium;
        button.SetDisplay(icon.IconTexture, new IconDisplayData(Tooltip(id, title)));
        button.Pressed += () => { if (_navigationEnabled) MenuRequested?.Invoke(id); };
    }

    private static string Tooltip(UiWindowId id, string title)
    {
        var events = InputMap.ActionGetEvents(id.ToString());
        return events.Count == 0 ? title : $"{title} ({events[0].AsText()})";
    }

    internal void PresentNotification(NotificationKind kind, int count)
    {
        if (kind != NotificationKind.UnreadMessages) throw new ArgumentOutOfRangeException(nameof(kind));
        _unreadCount = count;
        var tooltip = count == 0 ? "Messages, no unread messages" : $"Messages, {count} unread messages";
        _messages.Present(IconsOne.Software.EmailMessageUnreadClosed.IconTexture, Tooltip(UiWindowId.MessageMenu, tooltip), count);
    }

    internal void SetNavigationEnabled(bool enabled)
    {
        _navigationEnabled = enabled;
        if (!IsNodeReady()) return;
        if (!enabled) Collapse();
        foreach (var child in _buttons.GetChildren())
            if (child is Button button) button.Disabled = !enabled;
        _messages.Disabled = !enabled;
    }

    private void RequestMessages() { if (_navigationEnabled) MenuRequested?.Invoke(UiWindowId.MessageMenu); }

    public override void _ExitTree()
    {
        sMPGWM.Scripts.InputSystem.KeyBindingSettings.BindingsChanged -= RefreshTooltips;
        _messages.Pressed -= RequestMessages;
    }
}
