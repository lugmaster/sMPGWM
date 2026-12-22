using GodotAdvancedLogger.addons.godot_advanced_logger.core;
using System;
using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

public partial class ClickableIcon : Button
{
    private static readonly ContextLogger Log = new(nameof(ClickableIcon));

    internal object? Binding { get; set; }
    internal Color DisplayModulate { get; set; } = Colors.White;
    internal event Action<ClickableIcon, InputEvent>? InputReceived;
    internal event Action<ClickableIcon>? Exiting;
    internal Func<ClickableIcon, Variant>? DragRequested { get; set; }
    internal Func<ClickableIcon, Variant, bool>? DropValidated { get; set; }
    internal Action<ClickableIcon, Variant>? DropRequested { get; set; }

    public override void _GuiInput(InputEvent @event) => InputReceived?.Invoke(this, @event);
    public override Variant _GetDragData(Vector2 atPosition) => DragRequested?.Invoke(this) ?? default;
    public override bool _CanDropData(Vector2 atPosition, Variant data) => DropValidated?.Invoke(this, data) == true;
    public override void _DropData(Vector2 atPosition, Variant data) => DropRequested?.Invoke(this, data);
    public override void _ExitTree() => Exiting?.Invoke(this);
    private Texture2D? _iconTexture;
    private IconSize _iconSize = IconSize.Medium;
    private IconDisplayData _display = new();
    private IconDecoration _decoration;
    internal IconDisplayData Display => _display;
    private InventoryTooltip _tooltip;

    public void SetDisplay(Texture2D? texture, IconDisplayData display) => SetDisplay(texture, display, default);

    internal void SetDisplay(Texture2D? texture, IconDisplayData display, IconDecoration decoration)
    {
        DismissTooltip();
        if (_decoration.Tint != decoration.Tint) decoration.ApplyBackground(this);
        _decoration = decoration;
        QueueRedraw();
        _display = display;
        IconTexture = texture;
        TooltipText = display.Tooltip;
        if (IsNodeReady()) ApplyDisplay();
    }

    public override void _Draw() => _decoration.Draw(this);

    internal void PreviewQuantity(long remaining)
    {
        if (_display.Quantity is not { } current || current == remaining) return;
        _display = _display with { Quantity = remaining };
        GetNode<Label>("QuantityLabel").Text = IconDisplayData.FormatQuantity(remaining);
    }

    internal void DismissTooltip()
    {
        TooltipText = "";
        _tooltip.Dismiss();
    }

    public override GodotObject _MakeCustomTooltip(string forText) => _tooltip.Create(forText);

    private void ApplyDisplay()
    {
        var quantity = GetNode<Label>("QuantityLabel");
        quantity.Text = _display.Quantity.HasValue ? IconDisplayData.FormatQuantity(_display.Quantity.Value) : "";
        quantity.Visible = _display.Quantity.HasValue;
        quantity.MouseFilter = MouseFilterEnum.Ignore;
        quantity.FocusMode = FocusModeEnum.None;
        TooltipText = _display.Tooltip;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationApplicationFocusOut || what == NotificationWMWindowFocusOut)
            DismissTooltip();
        if (what == NotificationMouseEnter) TooltipText = _display.Tooltip;
    }

    public Texture2D? IconTexture
    {
        get => _iconTexture;
        set
        {
            _iconTexture = value;

            if (IsNodeReady())
                ApplyTexture();
        }
    }

    [Export]
    public IconSize IconSize
    {
        get => _iconSize;
        set
        {
            _iconSize = value;

            if (IsNodeReady())
                ApplySize();
        }
    }

    public override void _Ready()
    {
        if (_iconTexture == null && Icon != null)
            _iconTexture = Icon;

        ApplySize();
        ApplyTexture();
        ApplyDisplay();
    }

    private void ApplyTexture()
    {
        Icon = _iconTexture;
    }

    private void ApplySize()
    {
        ExpandIcon = true;
        CustomMinimumSize = _iconSize.Vector() + GetThemeStylebox("normal").GetMinimumSize();
    }
}
