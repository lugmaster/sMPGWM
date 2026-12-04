using Godot;

namespace sMPGWM.Scripts.UiSystem.Items;

internal static class StackGesture
{
    internal static int Half(int count) => count / 2;

    internal static StackGestureAction Classify(InputEventMouseButton mouse, int count)
    {
        if (mouse.ShiftPressed)
        {
            if (count > 1 && mouse.ButtonIndex == MouseButton.Left) return StackGestureAction.SplitDialog;
            if (count > 1 && mouse.ButtonIndex == MouseButton.Right) return StackGestureAction.PickHalf;
            return StackGestureAction.Normal;
        }
        return mouse.CtrlPressed && mouse.ButtonIndex == MouseButton.Left
            ? StackGestureAction.TransferStack : StackGestureAction.Normal;
    }
}
