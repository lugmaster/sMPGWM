using Godot;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class HotbarInputTests
{
    [Test]
    public void HoldEndsOnlyOnTheOriginalPhysicalKeyEvenAfterRebinding()
    {
        var focus = InputController.IsWindowFocused;
        var input = new InputController();
        using var alternate = new InputEventKey { PhysicalKeycode = Key.F9, ShiftPressed = true };
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            input.SetGameplayInputEnabled(true);
            var releases = 0;
            input.HotbarRequested += _ => Assert.That(input.BeginHotbarHold(), Is.True);
            input.HotbarReleased += () => releases++;
            using var press = new InputEventKey { PhysicalKeycode = Key.F9, ShiftPressed = true, Pressed = true };
            using var primaryUp = new InputEventKey { PhysicalKeycode = Key.Q };
            using var alternateUp = new InputEventKey { PhysicalKeycode = Key.F9 };
            InputMap.ActionAddEvent("Hotbar1", alternate);
            try
            {
                input._UnhandledInput(press);
                input._Input(primaryUp);
                Assert.That(releases, Is.Zero);
            }
            finally { InputMap.ActionEraseEvent("Hotbar1", alternate); }
            input._Input(alternateUp);
            Assert.That(releases, Is.EqualTo(1));
        }
        finally
        {
            input.Free();
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, focus);
        }
    }

    [Test]
    public void CommunicationsConsumesOnlyItsActiveOptionBeforeTheHotbar()
    {
        var focus = InputController.IsWindowFocused;
        using var context = new TestSessionContext();
        try
        {
            context.GameWorld.EnrollPlayer(1, "test:communications-input");
            context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            var player = context.GameSession.PlayerController;
            player.SetSessionActive(true);
            var presses = new List<int>();
            player.InputController.HotbarRequested += presses.Add;
            var communications = context.UiCanvas.GetNode<StationCommunications>(
                "Root/Hudlayer/PlayerHud/RadarAnchor/StationCommunications");
            var viewport = context.UiCanvas.GetViewport();
            using var first = new InputEventKey { PhysicalKeycode = Key.Key1, Keycode = Key.Key1, Pressed = true };
            using var second = new InputEventKey { PhysicalKeycode = Key.Key2, Keycode = Key.Key2, Pressed = true };
            using var cancel = new InputEventKey { PhysicalKeycode = Key.C, Keycode = Key.C, Pressed = true };
            communications.Warn(1, "Station", 100);
            viewport.PushInput(first, true);
            Assert.That(communications.Visible, Is.False);
            Assert.That(presses, Is.Empty);
            communications.Open(1, "Station");
            viewport.PushInput(second, true);
            Assert.That(communications.Visible, Is.True);
            Assert.That(presses, Is.EqualTo(new[] { 6 }));
            viewport.PushInput(cancel, true);
            Assert.That(communications.Visible, Is.False);
            viewport.PushInput(first, true);
            Assert.That(presses, Is.EqualTo(new[] { 6, 5 }));
        }
        finally
        {
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, focus);
        }
    }

    [TestCase(Key.Q, false, 0)]
    [TestCase(Key.E, false, 1)]
    [TestCase(Key.R, false, 2)]
    [TestCase(Key.F, false, 3)]
    [TestCase(Key.T, false, 4)]
    [TestCase(Key.Key1, false, 5)]
    [TestCase(Key.Key2, false, 6)]
    [TestCase(Key.Key3, false, 7)]
    [TestCase(Key.Key4, false, 8)]
    [TestCase(Key.Key5, false, 9)]
    [TestCase(Key.Key1, true, 10)]
    [TestCase(Key.Key0, true, 19)]
    public void DefaultShortcutActivatesOnlyTheExpectedHotbarSlot(Key key, bool shift, int expected)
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
