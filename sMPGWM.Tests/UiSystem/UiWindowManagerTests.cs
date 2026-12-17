using Godot;
using sMPGWM.Scripts.MessageSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.MessageStackSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem.InventoryMenu;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class UiWindowManagerTests
{
    [Test]
    public void ShortcutsReplaceTheVisibleMenuWithoutRestoringPlayerControls()
    {
        using var scene = new MenuScene();
        var blocking = new List<bool>();
        scene.Canvas.BlockingChanged += blocking.Add;

        scene.Press(Key.I);
        var inventory = scene.VisibleMenu;
        Assert.That(inventory, Is.TypeOf<InventoryMenu>());
        scene.Press(Key.M);
        Assert.That(scene.VisibleMenu, Is.TypeOf<MapMenu>());
        scene.Press(Key.I);
        Assert.That(scene.VisibleMenu, Is.SameAs(inventory));
        Assert.That(blocking, Is.EqualTo(new[] { true }));

        scene.Press(Key.I);
        Assert.That(scene.VisibleMenu, Is.Null);
        Assert.That(blocking, Is.EqualTo(new[] { true, false }));
    }

    [Test]
    public void EscapeClosesTheCurrentMenuAndRequiresANewPressToOpenMainMenu()
    {
        using var scene = new MenuScene();
        scene.Press(Key.I);
        var search = scene.VisibleMenu!.GetNode<LineEdit>("%PlayerInventory/%InventoryContainer/FilterToolbar/LineEdit");
        search.GrabFocus();
        Assert.That(search.HasFocus(), Is.True);
        scene.Press(Key.M);
        Assert.That(scene.VisibleMenu, Is.TypeOf<InventoryMenu>());

        scene.SendKey(Key.Escape, pressed: true);
        Assert.That(scene.VisibleMenu, Is.Null);
        scene.SendKey(Key.Escape, pressed: true, echo: true);
        Assert.That(scene.VisibleMenu, Is.Null);
        scene.SendKey(Key.Escape, pressed: true);
        Assert.That(scene.VisibleMenu, Is.Null);
        scene.SendKey(Key.Escape, pressed: false);
        scene.Press(Key.Escape);
        Assert.That(scene.VisibleMenu, Is.TypeOf<MainMenu>());
        scene.Press(Key.Escape);
        Assert.That(scene.VisibleMenu, Is.Null);
    }

    [Test]
    public void ToolbarSwitchesDirectlyBetweenMenusIncludingMainMenu()
    {
        using var scene = new MenuScene();
        var buttons = scene.Canvas.GetNode<Control>("%PlayerHud/%MenuToolbar/ButtonContainer");
        buttons.GetNode<Button>("MenuButtonContainer/InventoryButton").EmitSignal(Button.SignalName.Pressed);
        Assert.That(scene.VisibleMenu, Is.TypeOf<InventoryMenu>());
        buttons.GetNode<Button>("MenuButtonContainer/MapButton").EmitSignal(Button.SignalName.Pressed);
        Assert.That(scene.VisibleMenu, Is.TypeOf<MapMenu>());
        buttons.GetNode<Button>("NotificationContainer/NotificationIcon").EmitSignal(Button.SignalName.Pressed);
        Assert.That(scene.VisibleMenu, Is.TypeOf<MessageMenu>());
        buttons.GetNode<Button>("MenuButtonContainer/MainMenuButton").EmitSignal(Button.SignalName.Pressed);
        Assert.That(scene.VisibleMenu, Is.TypeOf<MainMenu>());
    }

    [Test]
    public void RequiredMessageBlocksEscapeAndMenuSwitchesUntilAcknowledged()
    {
        using var scene = new MenuScene();
        scene.Press(Key.M);
        scene.Canvas.PresentRequiredMessage(new PlayerMessage("notice", new MessageSender("system", "System"),
            "Notice", "Confirm", DateTimeOffset.UtcNow, 1, MessageType.Blocking, false, true));
        var message = scene.VisibleMenu;
        Assert.That(message, Is.TypeOf<MessageMenu>());
        scene.Press(Key.Escape);
        scene.Press(Key.I);
        Assert.That(scene.VisibleMenu, Is.SameAs(message));
        scene.Canvas.PresentRequiredMessage(null);
        Assert.That(scene.VisibleMenu, Is.Null);
    }

    internal sealed class MenuScene : IDisposable
    {
        internal UiCanvas Canvas { get; } = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();

        internal MenuScene()
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(Canvas);
            Canvas.SetNavigationEnabled(true);
        }

        internal Control? VisibleMenu
        {
            get
            {
                Control? visible = null;
                foreach (Control menu in Canvas.GetNode("%MenuHost/WindowScroll/WindowRow").GetChildren())
                {
                    if (!menu.IsVisibleInTree()) continue;
                    Assert.That(visible, Is.Null, "Only one menu may be visible.");
                    visible = menu;
                }
                Assert.That(Canvas.HasBlockingWindow, Is.EqualTo(visible != null));
                return visible;
            }
        }

        internal void Press(Key key)
        {
            SendKey(key, true);
            SendKey(key, false);
        }

        internal void SendKey(Key key, bool pressed, bool echo = false)
        {
            using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed, Echo = echo };
            Canvas.GetViewport().PushInput(input, true);
        }

        public void Dispose() => Canvas.Free();
    }
}
