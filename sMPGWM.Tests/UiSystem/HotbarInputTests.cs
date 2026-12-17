using Godot;
using sMPGWM.Scripts.InputSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class HotbarInputTests
{
    [TestCase(Key.Key1, false, 0)]
    [TestCase(Key.Key0, false, 9)]
    [TestCase(Key.Key1, true, 10)]
    [TestCase(Key.Key0, true, 19)]
    public void NumberAndShiftedNumberSelectTheExpectedHotbarRow(Key key, bool shift, int expected)
    {
        var focus = InputController.IsWindowFocused;
        var input = new InputController();
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            var presses = new List<int>();
            input.HotbarRequested += presses.Add;
            using var press = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true, ShiftPressed = shift };
            input.SetGameplayInputEnabled(true);
            input._UnhandledInput(press);
            press.Echo = true;
            input._UnhandledInput(press);
            input.SetGameplayInputEnabled(false);
            press.Echo = false;
            input._UnhandledInput(press);
            Assert.That(presses, Is.EqualTo(new[] { expected }));
        }
        finally
        {
            input.Free();
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, focus);
        }
    }
}
