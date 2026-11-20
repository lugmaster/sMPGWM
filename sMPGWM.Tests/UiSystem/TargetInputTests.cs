using Godot;
using sMPGWM.Scripts.InputSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class TargetInputTests
{
    private static readonly string[] Actions =
    [
        "TargetEnemySwitch", "TargetNearestEnemySwitch",
        "TargetUnhostileSwitch", "TargetNearestUnhostileSwitch"
    ];

    [TestCase("TargetEnemySwitch", Key.T, false)]
    [TestCase("TargetNearestEnemySwitch", Key.T, true)]
    [TestCase("TargetUnhostileSwitch", Key.G, false)]
    [TestCase("TargetNearestUnhostileSwitch", Key.G, true)]
    public void ShippedTargetBindingsKeepDistinctKeysAndModifiers(string action, Key key, bool shift)
    {
        var defaults = KeyBindingSettings.CreateDefaultBindings();
        var index = -1;
        for (var row = 0; row < KeyBindingCatalog.Actions.Length; row++)
            if (KeyBindingCatalog.Actions[row].Action == action) index = row;
        Assert.That(index, Is.GreaterThanOrEqualTo(0));
        Assert.That(KeyBindingCatalog.Actions[index].Context, Is.EqualTo(InputContext.Flight));
        Assert.That(defaults[index, 0], Is.TypeOf<InputEventKey>());
        var binding = (InputEventKey)defaults[index, 0]!;
        Assert.That(binding.PhysicalKeycode, Is.EqualTo(key));
        Assert.That(binding.ShiftPressed, Is.EqualTo(shift));
        Assert.That(binding.CtrlPressed || binding.AltPressed || binding.MetaPressed, Is.False);
        Assert.That(defaults[index, 1], Is.Null);
    }

    [Test]
    public void TargetReleasesKeepGroupsIndependentPreferNearestAndClearOnDisable()
    {
        var previousFocus = InputController.IsWindowFocused;
        var input = new InputController();
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            input.SetGameplayInputEnabled(true);
            foreach (var action in Actions) Input.ActionPress(action);
            input.SampleInput();
            AssertFlags(input, false, false, false, false);

            Input.ActionRelease("TargetEnemySwitch");
            input.SampleInput();
            AssertFlags(input, true, false, false, false);

            Input.ActionRelease("TargetUnhostileSwitch");
            input.SampleInput();
            AssertFlags(input, true, false, true, false);

            Input.ActionRelease("TargetNearestEnemySwitch");
            input.SampleInput();
            AssertFlags(input, false, true, true, false);

            Input.ActionRelease("TargetNearestUnhostileSwitch");
            input.SampleInput();
            AssertFlags(input, false, true, false, true);

            input.SetGameplayInputEnabled(false);
            AssertFlags(input, false, false, false, false);
            input.SampleInput();
            AssertFlags(input, false, false, false, false);
        }
        finally
        {
            foreach (var action in Actions) Input.ActionRelease(action);
            input.Free();
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, previousFocus);
        }
    }

    private static void AssertFlags(InputController input, bool enemy, bool nearestEnemy, bool unhostile, bool nearestUnhostile)
    {
        Assert.That(input.TargetEnemySwitchJustReleased, Is.EqualTo(enemy));
        Assert.That(input.TargetNearestEnemySwitchJustReleased, Is.EqualTo(nearestEnemy));
        Assert.That(input.TargetUnhostileSwitchJustReleased, Is.EqualTo(unhostile));
        Assert.That(input.TargetNearestUnhostileSwitchJustReleased, Is.EqualTo(nearestUnhostile));
    }
}
