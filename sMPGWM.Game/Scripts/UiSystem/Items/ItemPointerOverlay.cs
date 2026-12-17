using System;
using Godot;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Scripts.UiSystem.Items;

public partial class ItemPointerOverlay : Control
{
    private TextureRect _preview = null!;
    private Label _feedback = null!;
    private Action<Control?>? _targetChanged;
    private Control? _target;
    private object? _binding;
    private bool? _canDrop;

    public override void _Ready()
    {
        _preview = GetNode<TextureRect>("%ItemPointerPreview");
        _feedback = GetNode<Label>("%ItemPointerFeedback");
        Clear();
    }

    internal void TrackTarget(Action<Control?> targetChanged)
    {
        _targetChanged = targetChanged;
        UpdateTarget(GetViewport().GuiGetHoveredControl(), true);
    }

    internal void UpdateTarget(Control? target, bool force = false)
    {
        // Scrolling can rebind a pooled cell without moving the mouse.
        var binding = (target as ClickableIcon)?.Binding;
        if (!force && target == _target && ReferenceEquals(binding, _binding)) return;
        _target = target;
        _binding = binding;
        _targetChanged?.Invoke(target);
    }

    internal void UpdateDisplay(Texture2D? texture, string feedback, bool showPreview, bool canDrop)
    {
        SetPlacement(canDrop);
        _preview.Texture = texture;
        _preview.Visible = showPreview;
        _feedback.Text = feedback;
        _feedback.Show();
        Show();
        SetProcess(true);
        UpdatePosition();
    }

    internal void Clear()
    {
        _targetChanged = null;
        _target = null;
        _binding = null;
        SetPlacement(null);
        Hide();
        _preview.Hide();
        _preview.Texture = null;
        _feedback.Hide();
        _feedback.Text = "";
        SetProcess(false);
    }

    private void SetPlacement(bool? canDrop)
    {
        if (_canDrop == canDrop) return;
        _canDrop = canDrop;
        Cursors.SetPlacement(canDrop);
    }

    public override void _ExitTree() => SetPlacement(null);

    internal void SetDragPreviewFor(Control source, Texture2D? texture)
    {
        source.SetDragPreview(new TextureRect
        {
            Texture = texture,
            MouseFilter = MouseFilterEnum.Ignore,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            CustomMinimumSize = _preview.Size,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
        });
    }

    public override void _Process(double delta)
    {
        UpdateTarget(GetViewport().GuiGetHoveredControl());
        UpdatePosition();
    }

    private void UpdatePosition()
    {
        _preview.GlobalPosition = GetGlobalMousePosition() + new Vector2(16, 16);
        _feedback.GlobalPosition = _preview.GlobalPosition + new Vector2(0, _preview.Size.Y + 4);
    }
}
