using Godot;

namespace sMPGWM.Scripts.UtilitySystem.UiComponents;

[Tool]
public partial class IconWithLabel : BoxContainer
{
    private bool _labelBelow;

    [Export]
    public bool LabelBelow
    {
        get => _labelBelow;
        set
        {
            _labelBelow = value;
            ApplyLayout();
        }
    }

    public override void _Ready() => ApplyLayout();

    private void ApplyLayout()
    {
        Vertical = _labelBelow;
        var label = GetNodeOrNull<Label>("Value");
        var icon = GetNodeOrNull<TextureRect>("Icon");
        if (label == null || icon == null) return;
        MoveChild(label, _labelBelow ? 1 : 0);
        label.HorizontalAlignment = _labelBelow ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        icon.SizeFlagsHorizontal = _labelBelow ? SizeFlags.ShrinkCenter : SizeFlags.ShrinkEnd;
    }
}
