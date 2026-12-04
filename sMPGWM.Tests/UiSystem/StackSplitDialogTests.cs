using Godot;
using sMPGWM.Scripts.UiSystem.Items;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StackSplitDialogTests
{
    [Test]
    public void DialogStartsAtRoundedDownHalfAndReturnsOnlyConfirmedSelection()
    {
        var dialog = new StackSplitDialog();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(dialog);
        try
        {
            var picked = 0;
            dialog.ShowFor(25, quantity => picked = quantity);
            var slider = dialog.GetNode<HSlider>("Content/QuantitySlider");
            var amount = dialog.GetNode<SpinBox>("Content/Quantity");
            Assert.That(slider.Value, Is.EqualTo(12));
            Assert.That(amount.Value, Is.EqualTo(12));
            Assert.That(slider.MinValue, Is.EqualTo(1));
            Assert.That(slider.MaxValue, Is.EqualTo(24));
            Assert.That(amount.GetLineEdit().Text, Is.EqualTo("12"));
            dialog.EmitSignal(StackSplitDialog.SignalName.Confirmed);
            Assert.That(picked, Is.EqualTo(12));
            picked = 0;
            dialog.ShowFor(25, quantity => picked = quantity);
            slider.Value = 7;
            Assert.That(amount.Value, Is.EqualTo(7));
            Assert.That(amount.GetLineEdit().Text, Is.EqualTo("7"));
            dialog.Cancel();
            Assert.That(picked, Is.Zero);
            dialog.ShowFor(25, quantity => picked = quantity);
            amount.Value = 1;
            Assert.That(slider.Value, Is.EqualTo(1));
            dialog.EmitSignal(StackSplitDialog.SignalName.Confirmed);
            Assert.That(picked, Is.EqualTo(1));
            Assert.That(dialog.Visible, Is.False);
            dialog.EmitSignal(StackSplitDialog.SignalName.Confirmed);
            Assert.That(picked, Is.EqualTo(1));
        }
        finally { dialog.Free(); }
    }

    [TestCase(MouseButton.Left, true, true, 25, (int)StackGestureAction.SplitDialog)]
    [TestCase(MouseButton.Right, true, true, 25, (int)StackGestureAction.PickHalf)]
    [TestCase(MouseButton.Left, true, true, 1, (int)StackGestureAction.Normal)]
    [TestCase(MouseButton.Right, true, false, 1, (int)StackGestureAction.Normal)]
    [TestCase(MouseButton.Left, false, true, 25, (int)StackGestureAction.TransferStack)]
    public void SharedGesturesPrioritizeShiftAndLeaveSingleItemsUnsplit(MouseButton button, bool shift,
        bool control, int count, int expected)
    {
        using var mouse = new InputEventMouseButton { ButtonIndex = button, ShiftPressed = shift, CtrlPressed = control };
        Assert.That(StackGesture.Classify(mouse, count), Is.EqualTo((StackGestureAction)expected));
    }
}
