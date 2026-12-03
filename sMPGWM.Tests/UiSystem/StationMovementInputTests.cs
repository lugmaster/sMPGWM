using Godot;
using sMPGWM.Scripts.InputSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class StationMovementInputTests
{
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
            input.Free();
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, focused);
        }
    }
}
