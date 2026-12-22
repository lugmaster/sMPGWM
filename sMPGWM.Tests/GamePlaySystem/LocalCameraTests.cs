using sMPGWM.Scripts.GameplayDataSystem;
using System.Reflection;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.HudSystem.Hotbar;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.WorldSystem;
using sMPGWM.Tests.Support;
using PlayerController = sMPGWM.Scripts.PlayerControllerSystem.PlayerController;

namespace sMPGWM.Tests.GamePlaySystem;

[Category("Godot")]
public class LocalCameraTests
{
    [TestCase(false, 50, .28, .65)]
    [TestCase(false, 64, .28, .65)]
    [TestCase(true, 60, .14, .96)]
    [TestCase(true, 60, 0, 1)]
    public void VerticalLookAheadFollowsAimAgainstMotionAtAnyZoom(bool prediction, int percent, double smoothing, double firstSecond)
    {
        var focused = InputController.IsWindowFocused;
        var focus = typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!;
        var loader = ConfigLoader.Instance;
        using var previous = loader.GetValue("camera", "vertical_look_ahead_percent");
        using var previousSmoothing = loader.GetValue("camera", "vertical_look_ahead_smoothing_seconds");
        try
        {
            loader.SetValue("camera", "vertical_look_ahead_percent", percent);
            loader.SetValue("camera", "vertical_look_ahead_smoothing_seconds", smoothing);
            GameConfig.Load();
            using var context = new TestSessionContext();
            context.GameWorld.EnrollPlayer(1, "test:camera-aim");
            context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
            context.UiCanvas.GetNode<Control>("Root/Hudlayer").Hide();
            var player = context.GameSession.PlayerController;
            var ship = player.PlayerSession!.ControlledShip!;
            var camera = ship.GetNode<Camera2D>("LocalCamera");
            var view = camera.GetViewportRect();
            void Sample(int steps)
            {
                for (var i = 0; i < steps; i++)
                    player.SampleMovementInput(context.GameSession.NetworkManager.GetNetworkEntityIndex);
                camera.ForceUpdateScroll();
            }
            float ShipScreenY() => (ship.GetCanvasTransform() * ship.GlobalPosition).Y / view.Size.Y;

            focus.SetValue(null, true);
            player.SetSessionActive(true);
            player.UsePredictionCamera(prediction);
            ship.Teleport(new Vector2(100, 200), Mathf.Pi / 2, Vector2.Down * 100);
            var point = new Vector2(view.GetCenter().X, 1);
            using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
            Input.ParseInputEvent(motion);
            Input.FlushBufferedEvents();
            Sample(1);
            Input.ActionPress("RotateShip");
            Sample(SimulationTiming.StepsPerSecond);
            Assert.That(ShipScreenY(), Is.EqualTo(.5 + (percent / 100d - .5) * firstSecond).Within(.001));
            Sample(3 * SimulationTiming.StepsPerSecond);
            Assert.That(ship.ShipInputState.HasAim, Is.True);
            Assert.That(Mathf.Sin(ship.ShipInputState.AimAngle), Is.LessThan(-.2f));
            Assert.That(camera.Offset.X, Is.Zero);
            Assert.That(ShipScreenY(), Is.EqualTo(percent / 100f).Within(.001f));

            using var wheel = new InputEventMouseButton { ButtonIndex = MouseButton.WheelDown, Pressed = true, Factor = 30 };
            player.InputController._UnhandledInput(wheel);
            Assert.That(camera.Zoom.Y, Is.EqualTo(GameConfig.MinCameraZoom));
            Assert.That(ShipScreenY(), Is.EqualTo(percent / 100f).Within(.001f));

            Input.ActionRelease("RotateShip");
            ship.Velocity = Vector2.Up * 100;
            Sample(5);
            player.PlayerInputPolicy.SetHasBlockingWindow(true);
            Sample(1);
            player.PlayerInputPolicy.SetHasBlockingWindow(false);
            Sample(5);
            Assert.That(ShipScreenY(), Is.EqualTo(percent / 100f).Within(.001f));
            Sample(4 * SimulationTiming.StepsPerSecond);
            Assert.That(ShipScreenY(), Is.EqualTo(1 - percent / 100f).Within(.001f));
            ship.Teleport(new Vector2(500, 300), 0, Vector2.Zero);
            Sample(1);
            Assert.That(camera.Offset, Is.EqualTo(Vector2.Zero));
        }
        finally
        {
            Input.ActionRelease("RotateShip");
            focus.SetValue(null, focused);
            loader.SetValue("camera", "vertical_look_ahead_percent", previous);
            loader.SetValue("camera", "vertical_look_ahead_smoothing_seconds", previousSmoothing);
            GameConfig.Load();
        }
    }

    [Test]
    public void VerticalLookAheadSmoothingAcceptsZeroAndRejectsInvalidDurations()
    {
        const string key = "vertical_look_ahead_smoothing_seconds";
        var loader = ConfigLoader.Instance;
        using var previous = loader.GetValue("camera", key);
        try
        {
            loader.SetValue("camera", key, 0);
            Assert.That(GameConfig.ReadCameraVerticalLookAheadWeight(), Is.EqualTo(1));
            loader.SetValue("camera", key, 60);
            Assert.That(GameConfig.ReadCameraVerticalLookAheadWeight(), Is.Positive.And.LessThan(1));
            foreach (var invalid in new Variant[] { -.01, 61, double.NaN, double.PositiveInfinity, "0.28", true })
            {
                loader.SetValue("camera", key, invalid);
                Assert.That(() => GameConfig.ReadCameraVerticalLookAheadWeight(),
                    Throws.InvalidOperationException.With.Message.Contains(key));
            }
        }
        finally { loader.SetValue("camera", key, previous); }
    }

    [Test]
    public void VerticalLookAheadAcceptsCenteredAndFractionalPercentagesAndRejectsInvalidSettings()
    {
        var loader = ConfigLoader.Instance;
        using var previous = loader.GetValue("camera", "vertical_look_ahead_percent");
        try
        {
            loader.SetValue("camera", "vertical_look_ahead_percent", 50);
            Assert.That(GameConfig.ReadCameraVerticalOffsetFraction(), Is.Zero);
            loader.SetValue("camera", "vertical_look_ahead_percent", 57.5);
            Assert.That(GameConfig.ReadCameraVerticalOffsetFraction(), Is.EqualTo(.075f));
            foreach (var invalid in new Variant[] { 49, 100, double.NaN, double.PositiveInfinity, "58" })
            {
                loader.SetValue("camera", "vertical_look_ahead_percent", invalid);
                Assert.That(() => GameConfig.ReadCameraVerticalOffsetFraction(),
                    Throws.InvalidOperationException.With.Message.Contains("vertical_look_ahead_percent"));
            }
        }
        finally { loader.SetValue("camera", "vertical_look_ahead_percent", previous); }
    }

    [TestCase(.7f, 1f, 1f)]
    [TestCase(.5f, 1.5f, .85f)]
    [TestCase(.6f, .9f, .9f)]
    [TestCase(.5f, 1f, .5f)]
    public void MouseWheelRespectsConfiguredZoomLimitsOnlyDuringFlight(float minimum, float maximum, float initial)
    {
        var focused = InputController.IsWindowFocused;
        var focus = typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!;
        var loader = ConfigLoader.Instance;
        using var previousMin = loader.GetValue("camera", "min_zoom");
        using var previousDefault = loader.GetValue("camera", "default_zoom");
        using var previousMax = loader.GetValue("camera", "max_zoom");
        try
        {
            loader.SetValue("camera", "min_zoom", minimum);
            loader.SetValue("camera", "default_zoom", initial);
            loader.SetValue("camera", "max_zoom", maximum);
            GameConfig.Load();
            using var context = new TestSessionContext();
            context.GameWorld.EnrollPlayer(1, "test:camera-zoom");
            context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
            var player = context.GameSession.PlayerController;
            var camera = player.PlayerSession!.ControlledShip!.GetNode<Camera2D>("LocalCamera");
            var viewport = player.GetViewport();
            var view = viewport.GetVisibleRect();
            // The HUD covers the entire 64x64 headless window.
            context.UiCanvas.GetNode<Control>("Root/Hudlayer").Hide();
            var container = new SubViewportContainer { Size = view.Size, Stretch = true };
            container.AddChild(new SubViewport { HandleInputLocally = false });
            player.AddChild(container);
            using var wheel = new InputEventMouseButton { Position = view.GetCenter(), GlobalPosition = view.GetCenter() };
            void Scroll(MouseButton direction, float steps = 1)
            {
                wheel.ButtonIndex = direction;
                wheel.Factor = steps;
                wheel.Pressed = true;
                viewport.PushInput(wheel, true);
                wheel.Pressed = false;
                viewport.PushInput(wheel, true);
            }

            focus.SetValue(null, true);
            player.SetSessionActive(true);
            Assert.That(camera.Zoom, Is.EqualTo(Vector2.One * initial));
            Scroll(MouseButton.WheelDown);
            Assert.That(camera.Zoom, Is.EqualTo(Vector2.One * Math.Max(minimum, initial - .02f)));
            Scroll(MouseButton.WheelDown, 60);
            Assert.That(camera.Zoom, Is.EqualTo(Vector2.One * minimum));
            player.PlayerInputPolicy.SetAbilityTargeting(true, false);
            Scroll(MouseButton.WheelUp);
            Assert.That(camera.Zoom, Is.EqualTo(Vector2.One * minimum));
            player.PlayerInputPolicy.SetAbilityTargeting(false, false);
            Scroll(MouseButton.WheelUp, 60);
            Assert.That(camera.Zoom, Is.EqualTo(Vector2.One * maximum));

            context.UiCanvas.AddChild(new Control { Size = view.Size });
            Scroll(MouseButton.WheelDown);
            Assert.That(context.UiCanvas.IsPointerOverInteractiveUi(), Is.True);
            Assert.That(camera.Zoom, Is.EqualTo(Vector2.One * maximum));
        }
        finally
        {
            focus.SetValue(null, focused);
            loader.SetValue("camera", "min_zoom", previousMin);
            loader.SetValue("camera", "default_zoom", previousDefault);
            loader.SetValue("camera", "max_zoom", previousMax);
            GameConfig.Load();
        }
    }

    [Test]
    public void ScrollingFromEitherLimitReaches68PercentAndRefreshesTheZoomLabel()
    {
        var focused = InputController.IsWindowFocused;
        var focus = typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!;
        try
        {
            using var context = new TestSessionContext();
            context.GameWorld.EnrollPlayer(1, "test:camera-zoom-label");
            context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
            var player = context.GameSession.PlayerController;
            var camera = player.PlayerSession!.ControlledShip!.GetNode<Camera2D>("LocalCamera");
            var hud = context.UiCanvas.GetNode<PlayerHud>("%PlayerHud");
            var label = hud.GetNode<Label>("%ZoomLevel");
            context.UiCanvas.GetNode<Control>("Root/Hudlayer").Hide();
            focus.SetValue(null, true);
            player.SetSessionActive(true);
            using var wheel = new InputEventMouseButton { Pressed = true, Factor = 1 };
            void Scroll(MouseButton direction, int notches)
            {
                wheel.ButtonIndex = direction;
                for (var i = 0; i < notches; i++) player.InputController._UnhandledInput(wheel);
            }

            Assert.That(label.Visible, Is.False);
            Scroll(MouseButton.WheelDown, 9);
            Assert.That(camera.Zoom.X, Is.EqualTo(.5f));
            Assert.That(label.Text, Is.EqualTo("Zoom 50%"));
            hud._Process(.75);
            Assert.That(label.Visible, Is.True);
            Scroll(MouseButton.WheelUp, 9);
            Assert.That(camera.Zoom.X, Is.EqualTo(.68f));
            Assert.That(label.Text, Is.EqualTo("Zoom 68%"));
            hud._Process(.75);
            Assert.That(label.Visible, Is.True);
            hud._Process(.25);
            Assert.That(label.Visible, Is.False);

            Scroll(MouseButton.WheelUp, 16);
            Assert.That(camera.Zoom.X, Is.EqualTo(1f));
            hud._Process(1);
            Scroll(MouseButton.WheelUp, 1);
            Assert.That(label.Visible, Is.False);
            Scroll(MouseButton.WheelDown, 16);
            Assert.That(camera.Zoom.X, Is.EqualTo(.68f));
            Assert.That(label.Text, Is.EqualTo("Zoom 68%"));
        }
        finally { focus.SetValue(null, focused); }
    }

    [Test]
    public void DefaultZoomMustBeFiniteAndWithinCameraLimits()
    {
        var loader = ConfigLoader.Instance;
        using var previous = loader.GetValue("camera", "default_zoom");
        try
        {
            foreach (var invalid in new[] { GameConfig.MinCameraZoom * .5f, GameConfig.MaxCameraZoom * 2, float.NaN })
            {
                loader.SetValue("camera", "default_zoom", invalid);
                Assert.That(() => GameConfig.ReadCameraZoom(), Throws.InvalidOperationException.With.Message.Contains("default_zoom"));
            }
        }
        finally { loader.SetValue("camera", "default_zoom", previous); }
    }

    [Test]
    public void CameraFollowsByParentingAndSurvivesShipRemoval()
    {
        var host = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var world = new Node2D();
        host.AddChild(world);
        // Supply the UI's scene references without mounting or exercising the full HUD scene.
        var canvas = new UiCanvas();
        var hud = new PlayerHud();
        var windows = new UiWindowManager();
        var hotbar = new HotbarControl();
        var buttons = new GridContainer { Columns = 10 };
        SetField(hotbar, "_buttonContainer", buttons);
        SetField(hud, "_hotbarControl", hotbar);
        SetField(canvas, "_playerHud", hud);
        SetField(canvas, "_windowManager", windows);
        var store = new ItemStore();
        using var inventory = new InventoryController(store);
        using var equipment = new EquipmentController(store);
        using var transfer = new InventoryEquipmentTransferService(inventory, equipment);
        var player = new PlayerController();
        player.Initialize(canvas, transfer, _ => { }, world);
        host.AddChild(player);
        var participant = new PlayerSession { ControllingPeerId = 1 };
        var ship = ShipFactory.Create(GameplayDefinitions.Current.Ships.GetById("fighter"), "first", new Vector2(100, 200), 0, Vector2.Zero);
        try
        {
            world.AddChild(ship);
            participant.AssignShip(ship);
            player.BindParticipant(participant);
            var camera = ship.GetNode<Camera2D>("LocalCamera");
            Assert.That(camera.Position, Is.EqualTo(Vector2.Zero));
            Assert.That(camera.IgnoreRotation, Is.True);
            ship.Position += new Vector2(30, 50);
            ship.Rotation = 1;
            Assert.That(camera.GlobalPosition, Is.EqualTo(ship.GlobalPosition));
            Assert.That(camera.GetScreenRotation(), Is.Zero);
            ship.Teleport(new Vector2(900, 500), 2, Vector2.Zero);
            Assert.That(camera.GetScreenCenterPosition().DistanceTo(ship.GlobalPosition), Is.LessThan(0.01f));

            player.UsePredictionCamera(true);
            ship.ShipPresentation.Present(new Vector2(890, 495), 2);
            Assert.That(camera.GlobalPosition, Is.EqualTo(ship.DisplayedPosition));
            ship.ShipPresentation.Snap();
            Assert.That(camera.GlobalPosition, Is.EqualTo(ship.GlobalPosition));

            camera.Offset = new Vector2(0, -10);
            var lastView = camera.GetScreenCenterPosition();
            participant.AssignShip(null);
            Assert.That(camera.Offset, Is.EqualTo(Vector2.Zero));
            Assert.That(camera.GetScreenCenterPosition().DistanceTo(lastView), Is.LessThan(0.01f));
            ship.ShipPresentation.Present(Vector2.Zero, 0);
            Assert.That(camera.GlobalPosition.DistanceTo(lastView), Is.LessThan(0.01f));
            ship.Free();
            Assert.That(GodotObject.IsInstanceValid(camera), Is.True);
            Assert.That(camera.GetParent(), Is.SameAs(world));
            Assert.That(camera.GlobalPosition.DistanceTo(lastView), Is.LessThan(0.01f));
            Assert.That(player.IsProcessing(), Is.False, "Following must not need a player frame callback.");
        }
        finally
        {
            player.Shutdown();
            player.Free();
            world.Free();
            canvas.Free(); hud.Free(); windows.Free(); hotbar.Free(); buttons.Free();
        }
    }

    private static void SetField(object target, string name, object value) =>
        target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(target, value);
}
