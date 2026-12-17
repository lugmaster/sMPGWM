using Godot;
using sMPGWM.Scripts.InputSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class MovementInputTests
{
    [Test]
    public void FlightShortcutsDoNotAlsoNavigateOrActivateFocusedHudButtons()
    {
        var viewport = new SubViewport { Size = new(400, 300) };
        var input = new InputController();
        var focused = InputController.IsWindowFocused;
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(viewport);
            viewport.AddChild(input);
            var button = new Button { Text = "First" };
            viewport.AddChild(button);
            viewport.AddChild(new Button { Text = "Next", Position = new(200, 0) });
            button.GrabFocus();
            var presses = 0;
            button.Pressed += () => presses++;
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            input.SetGameplayInputEnabled(true);
            Tap(Key.Tab);
            Assert.That(viewport.GuiGetFocusOwner(), Is.SameAs(button));
            Tap(Key.Tab, true);
            Assert.That(viewport.GuiGetFocusOwner(), Is.SameAs(button));
            Tap(Key.Space);
            Assert.That(presses, Is.Zero);
            input.SetGameplayInputEnabled(false);
            Tap(Key.Space);
            Assert.That(presses, Is.EqualTo(1));
        }
        finally
        {
            viewport.Free();
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, focused);
        }

        void Tap(Key key, bool shift = false)
        {
            using var press = new InputEventKey { PhysicalKeycode = key, Keycode = key, ShiftPressed = shift, Pressed = true };
            viewport.PushInput(press, true);
            press.Pressed = false;
            viewport.PushInput(press, true);
        }
    }

    [Test]
    public void OpposingThrustBrakesUntilEitherActionIsReleased()
    {
        var input = new InputController();
        var focused = InputController.IsWindowFocused;
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            input.SetGameplayInputEnabled(true);
            Input.ActionPress("Backwards");
            input.SampleInput();
            Assert.That(input.Braking, Is.False);
            Assert.That(input.Direction.X, Is.LessThan(0));
            Input.ActionPress("Forwards");
            Input.ActionPress("StrafeRight");
            input.SampleInput();
            Assert.That(input.Braking, Is.True);
            Assert.That(input.Direction, Is.EqualTo(Vector2.Zero));
            Input.ActionRelease("Backwards");
            input.SampleInput();
            Assert.That(input.Braking, Is.False);
            Assert.That(input.Direction.X, Is.GreaterThan(0));
            Input.ActionPress("Backwards");
            input.SampleInput();
            input.SetGameplayInputEnabled(false);
            Assert.That(input.Braking, Is.False);
        }
        finally
        {
            Input.ActionRelease("Backwards");
            Input.ActionRelease("Forwards");
            Input.ActionRelease("StrafeRight");
            input.Free();
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, focused);
        }
    }

    [Test]
    public void DepartureRequiresHeldMovementToBeReleasedBeforeFlyingAgain()
    {
        var input = new InputController();
        var focused = InputController.IsWindowFocused;
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            input.SetGameplayInputEnabled(true);
            Input.ActionPress("Forwards");
            input.SampleInput();
            Assert.That(input.Direction.LengthSquared(), Is.GreaterThan(0));
            input.SetGameplayInputEnabled(false);
            input.RequireMovementRelease();
            input.SetGameplayInputEnabled(true);
            Input.ActionPress("Backwards");
            input.SampleInput();
            Assert.That(input.Braking, Is.False);
            Input.ActionRelease("Backwards");
            input.SampleInput();
            Assert.That(input.Direction, Is.EqualTo(Vector2.Zero));
            Input.ActionRelease("Forwards");
            input.SampleInput();
            Input.ActionPress("Forwards");
            input.SampleInput();
            Assert.That(input.Direction.LengthSquared(), Is.GreaterThan(0));
        }
        finally
        {
            Input.ActionRelease("Forwards");
            Input.ActionRelease("Backwards");
            input.Free();
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, focused);
        }
    }
}
