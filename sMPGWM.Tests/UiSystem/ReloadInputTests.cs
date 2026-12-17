using Godot;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.InputSystem;
using Dictionary = Godot.Collections.Dictionary;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class ReloadInputTests
{
    [Test]
    public void MissingReloadActionIsRejected()
    {
        var shipped = ConfigLoader.Instance.GetDefaultValue(KeyBindingSettings.ConfigSection, KeyBindingSettings.ConfigKey);
        using var incomplete = shipped.AsGodotDictionary().Duplicate(true);
        incomplete.Remove("ReloadWeapons");
        Assert.Throws<InvalidOperationException>(() => KeyBindingSettings.LoadConfiguration(shipped, incomplete, "test"));
    }

    [TestCase(0)]
    [TestCase(1)]
    public void RemappedReloadIsOnePressAndBlockedHoldRequiresRelease(int slot)
    {
        var original = KeyBindingSettings.CreateCurrentBindings();
        var focus = InputController.IsWindowFocused;
        var input = new InputController();
        var blocked = false;
        try
        {
            var bindings = KeyBindingSettings.CreateDefaultBindings();
            for (var row = 0; row < KeyBindingCatalog.Actions.Length; row++)
                if (KeyBindingCatalog.Actions[row].Action == "ReloadWeapons")
                {
                    bindings[row, 0] = bindings[row, 1] = null;
                    bindings[row, slot] = new InputEventKey { PhysicalKeycode = Key.F8 };
                }
            KeyBindingSettings.Apply(bindings);
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            input.SetPointerInputFilter(() => blocked);
            input.SetGameplayInputEnabled(true);
            Press(false); input.SampleInput();
            Press(true); input.SampleInput();
            Assert.That(input.ReloadWeaponsJustPressed, Is.True);
            input.SampleInput();
            Assert.That(input.ReloadWeaponsJustPressed, Is.False);
            blocked = true; input.SampleInput();
            blocked = false; input.SampleInput();
            Assert.That(input.ReloadWeaponsJustPressed, Is.False);
            Press(false); input.SampleInput();
            Press(true); input.SampleInput();
            Assert.That(input.ReloadWeaponsJustPressed, Is.True);
            input.SetGameplayInputEnabled(false);
            input.SetGameplayInputEnabled(true);
            input.SampleInput();
            Assert.That(input.ReloadWeaponsJustPressed, Is.False);
        }
        finally
        {
            Press(false); input.Free();
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, focus);
            KeyBindingSettings.Apply(original);
        }
    }

    private static void Press(bool pressed)
    {
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.F8, Keycode = Key.F8, Pressed = pressed });
        Input.FlushBufferedEvents();
    }
}
