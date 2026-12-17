using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;
using sMPGWM.Scripts.UtilitySystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem;

internal sealed class StationInventoryGestures
{
    private readonly Control _owner;
    private readonly InventoryContainer _station, _cargo;
    private readonly ItemPointerOverlay _pointer;
    private readonly StackSplitDialog _split;
    private readonly Action _cancel;
    private readonly Action<ClickableIcon, InputEvent> _input;
    private readonly Func<ClickableIcon, Variant> _drag;
    private readonly Func<ClickableIcon, Variant, bool> _canDrop;
    private readonly Action<ClickableIcon, Variant> _drop;
    private readonly Action<ClickableIcon, bool, int> _splitConfirmed;
    private readonly Action<int> _confirmSplit;
    private readonly Dictionary<ClickableIcon, bool> _cells = new();
    private ClickableIcon? _splitSource;
    private object? _splitBinding;
    private bool _splitSide;
    private ulong _dragToken;
    internal ClickableIcon? Source { get; set; }
    internal bool NativeDrag { get; private set; }
    internal bool Dropping { get; set; }
    internal bool SplitVisible => _split.Visible;

    internal StationInventoryGestures(Control owner, InventoryContainer station, InventoryContainer cargo, ItemPointerOverlay pointer,
        Action cancel, Action<ClickableIcon, InputEvent> input, Func<ClickableIcon, Variant> drag,
        Func<ClickableIcon, Variant, bool> canDrop, Action<ClickableIcon, Variant> drop,
        Action<ClickableIcon, bool, int> splitConfirmed)
    {
        _owner = owner; _station = station; _cargo = cargo; _pointer = pointer;
        _cancel = cancel; _input = input; _drag = drag; _canDrop = canDrop; _drop = drop;
        _splitConfirmed = splitConfirmed;
        _confirmSplit = ConfirmSplit;
        _split = new StackSplitDialog { Name = "StackSplitDialog" };
        owner.AddChild(_split);
        _split.Canceled += Cancel;
        _split.CloseRequested += Cancel;
    }

    private void Cancel() => _cancel();

    internal bool TryGetSide(ClickableIcon cell, out bool station) => _cells.TryGetValue(cell, out station);

    internal bool TryGetTarget(Control? hovered, out bool station, out ClickableIcon? cell)
    {
        cell = hovered as ClickableIcon;
        if (cell != null) return TryGetSide(cell, out station);
        station = _station.IsGridTarget(hovered);
        return station || _cargo.IsGridTarget(hovered);
    }

    internal void Register(ClickableIcon cell, bool station, bool draggable = true, bool droppable = true)
    {
        if (!_cells.TryAdd(cell, station)) return;
        cell.InputReceived += _input;
        cell.Exiting += Unregister;
        if (draggable) cell.DragRequested = _drag;
        if (!droppable) return;
        cell.DropValidated = _canDrop;
        cell.DropRequested = _drop;
    }

    private void Unregister(ClickableIcon cell)
    {
        if (!_cells.Remove(cell)) return;
        if (Source == cell || _splitSource == cell) _cancel();
        Detach(cell);
    }

    private void Detach(ClickableIcon cell)
    {
        cell.InputReceived -= _input;
        cell.Exiting -= Unregister;
        cell.DragRequested = null;
        cell.DropValidated = null;
        cell.DropRequested = null;
        cell.DismissTooltip();
    }

    internal void ClearCells()
    {
        _cancel();
        foreach (var cell in _cells.Keys) Detach(cell);
        _cells.Clear();
    }

    internal void ShowSplit(ClickableIcon cell, int count)
    {
        if (!_cells.TryGetValue(cell, out _splitSide)) return;
        _splitSource = cell;
        _splitBinding = cell.Binding;
        _split.ShowFor(count, _confirmSplit);
    }

    private void ConfirmSplit(int quantity)
    {
        var source = _splitSource;
        var binding = _splitBinding;
        _splitSource = null;
        _splitBinding = null;
        if (GodotObject.IsInstanceValid(source) && ReferenceEquals(source!.Binding, binding))
            _splitConfirmed(source, _splitSide, quantity);
    }

    internal Variant BeginDrag(ClickableIcon cell)
    {
        if (SplitVisible || Source != cell) return default;
        NativeDrag = true;
        _dragToken = RuntimeIds.Next();
        _pointer.SetDragPreviewFor(cell, cell.IconTexture);
        return _dragToken.ToString(CultureInfo.InvariantCulture);
    }

    internal bool MatchesDrag(Variant data) => NativeDrag && data.VariantType == Variant.Type.String &&
        ulong.TryParse(data.AsString(), out var token) && token != 0 && token == _dragToken;

    internal void Reset()
    {
        Source = null;
        _splitSource = null;
        _splitBinding = null;
        _dragToken = 0;
        var cancelDrag = NativeDrag && !Dropping && _owner.IsInsideTree();
        NativeDrag = false;
        if (GodotObject.IsInstanceValid(_split) && _split.Visible) _split.Cancel();
        if (GodotObject.IsInstanceValid(_pointer)) _pointer.Clear();
        if (cancelDrag) _owner.GetViewport().GuiCancelDrag();
    }

    internal void Input(InputEvent input, bool carrying)
    {
        if (SplitVisible || !carrying || input is not InputEventMouseButton { Pressed: true } mouse) return;
        if (mouse.ButtonIndex == MouseButton.Right)
        {
            _cancel();
            _owner.GetViewport().SetInputAsHandled();
        }
        else if (mouse.ButtonIndex == MouseButton.Left)
        {
            var hovered = _owner.GetViewport().GuiGetHoveredControl();
            if (hovered == null || hovered != _station && hovered != _cargo &&
                !_station.IsAncestorOf(hovered) && !_cargo.IsAncestorOf(hovered)) _cancel();
        }
    }

    internal void Notification(int what)
    {
        if (what == Node.NotificationApplicationFocusOut || what == Node.NotificationWMWindowFocusOut ||
            what == Node.NotificationDragEnd && NativeDrag) _cancel();
    }
}
