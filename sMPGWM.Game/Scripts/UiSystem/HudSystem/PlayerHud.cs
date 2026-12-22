using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using HotbarControl = sMPGWM.Scripts.UiSystem.HudSystem.Hotbar.HotbarControl;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class PlayerHud : Control
{
    private static readonly ContextLogger Log = new(nameof(PlayerHud));

    internal event Action<int>? HotbarSlotPressed;
    internal event Action<UiWindowId>? MenuRequested;
    private MenuToolbarControl _toolbar = null!;
    private Label _zoomLevel = null!;
    private double _zoomSecondsLeft;
    internal void SetNavigationEnabled(bool enabled) => _toolbar.SetNavigationEnabled(enabled);
    internal void SetUnreadMessages(int count) => _toolbar.PresentNotification(NotificationKind.UnreadMessages, count);
    private void RequestMenu(UiWindowId id) => MenuRequested?.Invoke(id);


    private HotbarControl _hotbarControl = null!;
    private bool _isProcessingInput;
    internal HotbarControl HotbarControl => _hotbarControl;
    private TargetBracketControl _brackets = null!;

    internal void BindSensors(SensorSystem.ShipSensorController? sensors, NetworkSystem.NetworkManager? network)
    {
        GetNode<RadarControl>("RadarAnchor/RadarControl").Bind(sensors);
        GetNode<ScannerControl>("ScannerAnchor/ScannerControl").Bind(sensors, network);
        _brackets.ShipSensorController = sensors;
    }

    public override void _EnterTree()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Resolving scene controls.");
        _toolbar = GetNode<MenuToolbarControl>("%MenuToolbar");
        _zoomLevel = GetNode<Label>("%ZoomLevel");
        _hotbarControl = GetNode<HotbarControl>("%HotbarControl");
        _brackets = new TargetBracketControl { Name = "TargetBrackets", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_brackets);
        _brackets.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MoveChild(_brackets, 0);
    }

    public override void _Ready()
    {
        SetProcess(false);
        _toolbar.MenuRequested += RequestMenu;
        _hotbarControl.SlotPressed += OnHotbarSlotPressed;
        _hotbarControl.Resized += ApplyLayout;

        GetViewport().SizeChanged += ApplyLayout;
        ApplyLayout();
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Interface ready.");
    }

    internal void ShowCameraZoom(float zoom)
    {
        _zoomLevel.Text = $"Zoom {zoom:0.##%}";
        _zoomLevel.Show();
        _zoomSecondsLeft = 1;
        SetProcess(true);
    }

    public override void _Process(double delta)
    {
        _zoomSecondsLeft -= delta;
        if (_zoomSecondsLeft > 0) return;
        _zoomLevel.Hide();
        SetProcess(false);
    }

    public override void _ExitTree()
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug("Releasing interface bindings.");
        _toolbar.MenuRequested -= RequestMenu;
        if (_hotbarControl != null)
        {
            _hotbarControl.SlotPressed -= OnHotbarSlotPressed;
            _hotbarControl.Resized -= ApplyLayout;
        }

        GetViewport().SizeChanged -= ApplyLayout;
    }

    private void ApplyLayout()
    {
        var hotbar = _hotbarControl.GetGlobalRect();
        PositionSensorPanel(GetNode<Control>("ScannerAnchor"), hotbar);
        PositionSensorPanel(GetNode<Control>("RadarAnchor"), hotbar);
    }

    private void PositionSensorPanel(Control anchor, Rect2 hotbar)
    {
        var panel = anchor.GetGlobalRect();
        var overlapsHorizontally = panel.Position.X < hotbar.End.X && panel.End.X > hotbar.Position.X;
        var bottom = GetGlobalRect().End.Y - 24;
        var lift = overlapsHorizontally ? Mathf.Max(0, bottom - hotbar.Position.Y + 8) : 0;
        anchor.OffsetTop = -280 - lift;
        anchor.OffsetBottom = -24 - lift;
    }

    private void OnHotbarSlotPressed(int slotIndex)
    {
        if (!_isProcessingInput)
            return;

        HotbarSlotPressed?.Invoke(slotIndex);
    }

    internal void SetHotbarIcons(IReadOnlyList<IconDefinition> iconDefinitions)
    {
        if (Log.IsEnabled(LogLevel.Debug)) Log.Debug(
            $"Updating hotbar icons: count={iconDefinitions.Count}.");
        _hotbarControl.SetIcons(iconDefinitions);
    }

    internal void SetGameplayInputEnabled(bool enabled)
    {
        _isProcessingInput = enabled;
        _hotbarControl.SetGameplayInputEnabled(enabled);
    }
}
