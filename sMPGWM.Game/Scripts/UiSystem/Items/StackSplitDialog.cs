using System;
using System.Globalization;
using Godot;

namespace sMPGWM.Scripts.UiSystem.Items;

internal partial class StackSplitDialog : Control
{
    [Signal] public delegate void ConfirmedEventHandler();
    [Signal] public delegate void CanceledEventHandler();
    [Signal] public delegate void CloseRequestedEventHandler();

    private HSlider _slider = null!;
    private SpinBox _amount = null!;
    private Panel _panel = null!;
    private VBoxContainer _content = null!;
    private Action<int>? _confirmed;

    public StackSplitDialog()
    {
        Visible = false;
        TopLevel = true;
        ZIndex = 100;
        MouseFilter = MouseFilterEnum.Stop;
    }

    public override void _Ready()
    {
        var backdrop = new ColorRect
        {
            Color = new Color(0, 0, 0, 0.45f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _panel = new Panel { MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = new Color(0.08f, 0.09f, 0.11f),
            BorderColor = new Color(0.3f, 0.32f, 0.36f),
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4
        });
        AddChild(_panel);
        _content = new VBoxContainer { Name = "Content", CustomMinimumSize = new Vector2(288, 0) };
        _content.AddChild(new Label { Text = "Split stack" });
        _content.AddChild(new Label { Text = "Quantity to pick up" });
        _slider = new HSlider { Name = "QuantitySlider", MinValue = 1, Step = 1 };
        _amount = new SpinBox { Name = "Quantity", MinValue = 1, Step = 1 };
        _content.AddChild(_slider);
        _content.AddChild(_amount);
        var buttons = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.End };
        var cancel = new Button { Text = "Cancel" };
        var confirm = new Button { Text = "Pick up" };
        buttons.AddChild(cancel);
        buttons.AddChild(confirm);
        _content.AddChild(buttons);
        AddChild(_content);
        _slider.ValueChanged += SetAmount;
        _amount.ValueChanged += value =>
        {
            _slider.SetValueNoSignal(value);
            UpdateAmountText(value);
        };
        cancel.Pressed += () => EmitSignal(SignalName.Canceled);
        confirm.Pressed += () => EmitSignal(SignalName.Confirmed);
        Confirmed += Confirm;
        Canceled += Cancel;
        CloseRequested += Cancel;
    }

    internal void ShowFor(int stackCount, Action<int> confirmed)
    {
        if (stackCount <= 1) throw new ArgumentOutOfRangeException(nameof(stackCount));
        _confirmed = confirmed;
        _slider.MaxValue = _amount.MaxValue = stackCount - 1;
        _slider.SetValueNoSignal(StackGesture.Half(stackCount));
        SetAmount(_slider.Value);
        Size = GetViewportRect().Size;
        GlobalPosition = Vector2.Zero;
        var panelSize = _content.GetCombinedMinimumSize() + new Vector2(32, 32);
        _panel.Position = (Size - panelSize) / 2;
        _panel.Size = panelSize;
        _content.Position = _panel.Position + new Vector2(16, 16);
        _content.Size = panelSize - new Vector2(32, 32);
        Show();
        _amount.GetLineEdit().GrabFocus();
        _amount.GetLineEdit().SelectAll();
    }

    internal void Cancel()
    {
        _confirmed = null;
        Hide();
    }

    private void SetAmount(double value)
    {
        _amount.SetValueNoSignal(value);
        UpdateAmountText(value);
    }

    private void UpdateAmountText(double value) =>
        _amount.GetLineEdit().Text = ((int)value).ToString(CultureInfo.InvariantCulture);

    private void Confirm()
    {
        var confirmed = _confirmed;
        if (confirmed == null) return;
        if (int.TryParse(_amount.GetLineEdit().Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var typed))
            _amount.Value = Math.Clamp(typed, 1, (int)_amount.MaxValue);
        var quantity = (int)_amount.Value;
        _confirmed = null;
        Hide();
        confirmed(quantity);
    }

    public override void _Input(InputEvent input)
    {
        if (!Visible || input is not InputEventKey { Pressed: true } key) return;
        if (key.Keycode == Key.Escape) EmitSignal(SignalName.Canceled);
        else if (key.Keycode is Key.Enter or Key.KpEnter) EmitSignal(SignalName.Confirmed);
        else return;
        GetViewport().SetInputAsHandled();
    }

    public override void _GuiInput(InputEvent input)
    {
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Right })
            EmitSignal(SignalName.Canceled);
        AcceptEvent();
    }
}
