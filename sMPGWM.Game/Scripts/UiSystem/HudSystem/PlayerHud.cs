using System;
using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using HotbarControl = sMPGWM.Scripts.UiSystem.HudSystem.Hotbar.HotbarControl;
using Logger = sMPGWM.Scripts.LoggingSystem.Logger;

namespace sMPGWM.Scripts.UiSystem.HudSystem;

public partial class PlayerHud : Control
{
    internal event Action<int>? HotbarSlotPressed;
    internal event Action<UiWindowId>? MenuRequested;
    private MenuToolbarControl _toolbar = null!;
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
        Logger.Trace($"{nameof(PlayerHud)}.{nameof(_EnterTree)} called.");
        _toolbar = GetNode<MenuToolbarControl>("%MenuToolbar");
        _hotbarControl = GetNode<HotbarControl>("%HotbarControl");
        _brackets = new TargetBracketControl { Name = "TargetBrackets", MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_brackets);
        _brackets.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        MoveChild(_brackets, 0);
    }

    public override void _Ready()
    {
        Logger.Trace($"{nameof(PlayerHud)}.{nameof(_Ready)} called.");
        _toolbar.MenuRequested += RequestMenu;
        _hotbarControl.SlotPressed += OnHotbarSlotPressed;
        _hotbarControl.Resized += ApplyLayout;

        GetViewport().SizeChanged += ApplyLayout;
        ApplyLayout();
        Logger.Debug($"{nameof(PlayerHud)}.{nameof(_Ready)} loaded.");
    }

    public override void _ExitTree()
    {
        Logger.Trace($"{nameof(PlayerHud)}.{nameof(_ExitTree)} called.");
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

    // public void Bind(Object state // LivingintEntitityState
    //     , IReadOnlyCollection<StatType> visibleStats)
    // {
    //     Logger.Debug($"{nameof(PlayerHud)}.{nameof(Bind)} called.");
    // }

    internal void SetHotbarIcons(IReadOnlyList<IconDefinition> iconDefinitions)
    {
        Logger.Debug(
            $"{nameof(PlayerHud)}.{nameof(SetHotbarIcons)} called with {nameof(iconDefinitions)} count={iconDefinitions.Count}.");
        _hotbarControl.SetIcons(iconDefinitions);
    }

    internal void SetGameplayInputEnabled(bool enabled)
    {
        _isProcessingInput = enabled;
        _hotbarControl.SetGameplayInputEnabled(enabled);
    }
}
