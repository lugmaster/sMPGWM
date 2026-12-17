using Godot;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.PlayerControllerSystem;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class TargetInputTests
{
    private static readonly string[] Actions =
    [
        "TargetEnemySwitch", "TargetNearestEnemySwitch",
        "TargetUnhostileSwitch", "TargetNearestUnhostileSwitch"
    ];

    [Test]
    public void SelectionUsesMiddleMouseAndCannotShareRotationOrWeaponBindings()
    {
        var bindings = KeyBindingSettings.CreateDefaultBindings();
        var selection = ActionIndex("SelectTarget");
        var rotation = ActionIndex("RotateShip");
        var fire = ActionIndex("PrimaryFire");
        Assert.That(KeyBindingCatalog.Actions[selection].Context, Is.EqualTo(InputContext.Flight));
        Assert.That(((InputEventMouseButton)bindings[selection, 0]!).ButtonIndex, Is.EqualTo(MouseButton.Middle));
        Assert.That(((InputEventMouseButton)bindings[rotation, 0]!).ButtonIndex, Is.EqualTo(MouseButton.Right));
        Assert.That(KeyBindingSettings.IsValid(bindings), Is.True);
        bindings[selection, 0] = bindings[fire, 0];
        Assert.That(KeyBindingSettings.IsValid(bindings), Is.False);
        bindings[selection, 0] = bindings[rotation, 0];
        Assert.That(KeyBindingSettings.IsValid(bindings), Is.False);
        bindings[selection, 0] = new InputEventMouseButton { ButtonIndex = MouseButton.Middle };
        bindings[selection, 1] = bindings[selection, 0];
        Assert.That(KeyBindingSettings.IsValid(bindings), Is.False);
    }

    [Test]
    public void UnhandledMiddlePressSelectsOnceWhileHeldRotationRemainsAvailable()
    {
        var focus = InputController.IsWindowFocused;
        var input = new InputController();
        var viewport = CreateViewport(input);
        var selections = 0;
        var selectedPosition = Vector2.Zero;
        input.TargetSelectionRequested += position => { selections++; selectedPosition = position; };
        using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Position = new(70, 80), Pressed = true };
        try
        {
            Focus(true);
            input.SetGameplayInputEnabled(true);
            Input.ActionRelease("RotateShip");
            input.SampleInput();
            viewport.PushInput(click, true);
            Input.ActionPress("RotateShip");
            input.SampleInput();
            Assert.That(selections, Is.EqualTo(1));
            Assert.That(selectedPosition, Is.EqualTo(click.Position));
            Assert.That(viewport.IsInputHandled(), Is.True);
            Assert.That(input.RotateShipButtonPressed, Is.True);
            Assert.That(input.PrimaryFirePressed, Is.False);
            input.SampleInput();
            Assert.That(selections, Is.EqualTo(1));
            click.Pressed = false;
            viewport.PushInput(click, true);
            Assert.That(selections, Is.EqualTo(1));
            click.Pressed = true;
            click.ButtonIndex = MouseButton.Left;
            viewport.PushInput(click, true);
            Assert.That(selections, Is.EqualTo(1));
        }
        finally
        {
            Input.ActionRelease("RotateShip");
            viewport.Free();
            Focus(focus);
        }
    }

    [Test]
    public void UiHandledClickNeverReachesSelection()
    {
        var focus = InputController.IsWindowFocused;
        var input = new InputController();
        var viewport = CreateViewport(input);
        var control = new Control { Size = new(100, 100), MouseFilter = Control.MouseFilterEnum.Stop };
        viewport.AddChild(control);
        var selections = 0;
        input.TargetSelectionRequested += _ => selections++;
        using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Position = new(40, 50), Pressed = true };
        try
        {
            Focus(true);
            input.SetGameplayInputEnabled(true);
            viewport.PushInput(click, true);
            Assert.That(viewport.IsInputHandled(), Is.True);
            Assert.That(selections, Is.Zero);
            click.Pressed = false;
            viewport.PushInput(click, true);
            click.Pressed = true;
            click.Position = new(200, 200);
            viewport.PushInput(click, true);
            Assert.That(selections, Is.EqualTo(1));
        }
        finally { viewport.Free(); Focus(focus); }
    }

    [Test]
    public void SelectionResumesOnlyAfterTargetingReleaseAndFocusRecovery()
    {
        var focus = InputController.IsWindowFocused;
        var input = new InputController();
        var viewport = CreateViewport(input);
        var policy = new PlayerInputPolicy();
        var selections = 0;
        input.TargetSelectionRequested += _ => selections++;
        input.SetPointerInputFilter(() => !policy.CanUseFlightPointerActions(false));
        using var click = new InputEventMouseButton { ButtonIndex = MouseButton.Middle, Position = new(70, 80) };
        void Press()
        {
            click.Pressed = true;
            viewport.PushInput(click, true);
            click.Pressed = false;
            viewport.PushInput(click, true);
        }
        try
        {
            Focus(true);
            policy.SetSessionActive(true);
            input.SetGameplayInputEnabled(true);
            policy.SetAbilityTargeting(true, false);
            Press();
            policy.SetAbilityTargeting(false, true);
            Press();
            Assert.That(selections, Is.Zero, "targeting and release");
            policy.SetAbilityTargeting(false, false);
            Press();
            Assert.That(selections, Is.EqualTo(1));

            Focus(false);
            Press();
            Focus(true);
            input.SetGameplayInputEnabled(false);
            Press();
            Assert.That(selections, Is.EqualTo(1), "lost focus or gameplay input disabled");
            input.SetGameplayInputEnabled(true);
            Press();
            Assert.That(selections, Is.EqualTo(2));
        }
        finally { viewport.Free(); Focus(focus); }
    }

    [Test]
    public void RemappedSelectionUsesExactModifiersAndIgnoresKeyboardEcho()
    {
        var original = KeyBindingSettings.CreateCurrentBindings();
        var focus = InputController.IsWindowFocused;
        var input = new InputController();
        var viewport = CreateViewport(input);
        var selections = 0;
        input.TargetSelectionRequested += _ => selections++;
        using var key = new InputEventKey { PhysicalKeycode = Key.F8, Keycode = Key.F8, Pressed = true };
        try
        {
            var bindings = KeyBindingSettings.CreateDefaultBindings();
            bindings[ActionIndex("SelectTarget"), 0] = new InputEventKey { PhysicalKeycode = Key.F8, ShiftPressed = true };
            KeyBindingSettings.Apply(bindings);
            Focus(true);
            input.SetGameplayInputEnabled(true);
            viewport.PushInput(key, true);
            Assert.That(selections, Is.Zero);
            key.ShiftPressed = true;
            key.Echo = true;
            viewport.PushInput(key, true);
            Assert.That(selections, Is.Zero);
            key.Echo = false;
            viewport.PushInput(key, true);
            Assert.That(selections, Is.EqualTo(1));
        }
        finally { viewport.Free(); Focus(focus); KeyBindingSettings.Apply(original); }
    }

    private static SubViewport CreateViewport(InputController input)
    {
        var viewport = new SubViewport { Size = new(400, 300) };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(viewport);
        viewport.AddChild(input);
        viewport.NotifyMouseEntered();
        return viewport;
    }

    private static int ActionIndex(string action)
    {
        for (var index = 0; index < KeyBindingCatalog.Actions.Length; index++)
            if (KeyBindingCatalog.Actions[index].Action == action) return index;
        throw new AssertionException("Missing input action " + action);
    }

    private static void Focus(bool value) => typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, value);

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
