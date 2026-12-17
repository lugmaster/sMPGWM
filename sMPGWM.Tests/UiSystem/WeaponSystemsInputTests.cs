using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.InputSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class WeaponSystemsInputTests
{
    [Test]
    public void MissingWeaponSystemsToggleIsRejected()
    {
        var shipped = ConfigLoader.Instance.GetDefaultValue(KeyBindingSettings.ConfigSection, KeyBindingSettings.ConfigKey);
        using var incomplete = shipped.AsGodotDictionary().Duplicate(true);
        incomplete.Remove("ToggleWeaponSystems");
        Assert.Throws<InvalidOperationException>(() => KeyBindingSettings.LoadConfiguration(shipped, incomplete, "test"));
    }

    [TestCase(0)]
    [TestCase(1)]
    public void RemappedToggleFiresOncePerPressAndIsClearedWhenControlIsLost(int slot)
    {
        var original = KeyBindingSettings.CreateCurrentBindings();
        var focus = InputController.IsWindowFocused;
        var input = new InputController();
        using var press = new InputEventKey { PhysicalKeycode = Key.F8, Keycode = Key.F8, Pressed = true };
        try
        {
            var bindings = KeyBindingSettings.CreateDefaultBindings();
            for (var row = 0; row < KeyBindingCatalog.Actions.Length; row++)
                if (KeyBindingCatalog.Actions[row].Action == "ToggleWeaponSystems")
                {
                    bindings[row, 0] = bindings[row, 1] = null;
                    bindings[row, slot] = new InputEventKey { PhysicalKeycode = Key.F8 };
                }
            KeyBindingSettings.Apply(bindings);
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            input.SetPointerInputFilter(() => true);
            input.SetGameplayInputEnabled(true);
            input._UnhandledInput(press);
            input.SampleInput();
            Assert.That(input.ToggleWeaponSystemsJustPressed, Is.True);
            press.Echo = true;
            input._UnhandledInput(press);
            input.SampleInput();
            Assert.That(input.ToggleWeaponSystemsJustPressed, Is.False);
            press.Echo = false;
            press.ShiftPressed = true;
            input._UnhandledInput(press);
            input.SampleInput();
            Assert.That(input.ToggleWeaponSystemsJustPressed, Is.False);
            press.ShiftPressed = false;
            input._UnhandledInput(press);
            input.SetGameplayInputEnabled(false);
            input._UnhandledInput(press);
            input.SetGameplayInputEnabled(true);
            input.SampleInput();
            Assert.That(input.ToggleWeaponSystemsJustPressed, Is.False);
        }
        finally
        {
            input.Free();
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, focus);
            KeyBindingSettings.Apply(original);
        }
    }
}
