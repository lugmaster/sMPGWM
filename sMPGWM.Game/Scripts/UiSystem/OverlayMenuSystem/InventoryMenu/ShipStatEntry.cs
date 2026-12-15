using System.Collections.Generic;
using Godot;
using sMPGWM.Scripts.UiSystem.Items;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

public partial class ShipStatEntry : PanelContainer
{
    [Export] public StyleBox TooltipStyle { get; set; } = null!;
    private Label _caption = null!;
    private Label _value = null!;
    private ShipStatOverview _overview = null!;
    private int _index;
    private InventoryTooltip _tooltip;
    private List<TooltipHighlight>? _highlights;
    private string? _tooltipText;
    private long _tooltipSecond;

    public override void _Ready()
    {
        _caption = GetNode<Label>("Content/Caption");
        _value = GetNode<Label>("Content/Value");
        SetProcess(false);
    }

    internal void Render(ShipStatOverview overview, int index)
    {
        _overview = overview;
        _index = index;
        var row = overview.Rows[index];
        _caption.Text = row.Label;
        _value.Text = row.Value;
        Modulate = row.Available ? Colors.White : new Color(1f, 1f, 1f, 0.55f);
        _tooltipText = null;
        if (_tooltip.Active is RichTextLabel label) InventoryTooltip.Update(label, _GetTooltip(Vector2.Zero), _highlights!);
        Show();
    }

    public override string _GetTooltip(Vector2 atPosition)
    {
        if (_overview == null || _index >= _overview.Rows.Count) return "";
        var second = _overview.TooltipSecond;
        if (_tooltipText != null && _tooltipSecond == second) return _tooltipText;
        _tooltipSecond = second;
        _highlights ??= new();
        _highlights.Clear();
        return _tooltipText = _overview.Tooltip(_index, _highlights);
    }

    public override GodotObject _MakeCustomTooltip(string forText)
    {
        SetProcess(true);
        var compact = _overview != null && _index < _overview.Rows.Count && _overview.Rows[_index].Id == "energy_consumption";
        return _tooltip.Create(forText, _highlights, TooltipStyle, compact ? 14 : null);
    }

    public override void _Process(double delta)
    {
        if (_tooltip.Active is not RichTextLabel label) SetProcess(false);
        else if (_tooltipSecond != _overview.TooltipSecond) InventoryTooltip.Update(label, _GetTooltip(Vector2.Zero), _highlights!);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationVisibilityChanged && !IsVisibleInTree()) DismissTooltip();
    }

    internal void DismissTooltip()
    {
        SetProcess(false);
        _tooltip.Dismiss();
    }
}
