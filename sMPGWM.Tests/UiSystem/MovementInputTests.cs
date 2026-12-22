using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class MovementInputTests
{
    [Test]
    public void AfterburnerAndEnergyDemandRequireBothSpaceAndForwardThrust()
    {
        var focused = InputController.IsWindowFocused;
        var focus = typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!;
        using var context = new TestSessionContext();
        try
        {
            context.GameWorld.EnrollPlayer(1, "test:afterburner-input");
            context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
            var player = context.GameSession.PlayerController;
            var network = context.GameSession.NetworkManager;
            var ship = player.PlayerSession!.ControlledShip!;
            var runtime = ship.ShipRuntime;
            focus.SetValue(null, true);
            player.SetSessionActive(true);
            var tick = 0L;
            void Step(int count = 1)
            {
                for (var i = 0; i < count; i++)
                {
                    player.SampleMovementInput(network.GetNetworkEntityIndex);
                    network.GameplaySimulation.Step(++tick, _ => true, (_, _, _) => { });
                    ship.ShipPresentation.UpdateEngine(SimulationTiming.DeltaSeconds);
                }
            }

            SendKey(Key.W, true);
            Step(12);
            Assert.That(ship.FlightState, Is.EqualTo(FlightState.Accelerating));
            var demand = runtime.EnergyConsumption;
            var visuals = ship.ShipPresentation.Visuals;
            var boost = visuals.GetNode<AudioStreamPlayer2D>("EngineAfterburner");
            var jet = visuals.GetNode<ColorRect>("Thruster0/Flame");
            Assert.That(boost.Playing, Is.False);

            SendKey(Key.Space, true);
            Step();
            Assert.That(ship.FlightState, Is.EqualTo(FlightState.Afterburning));
            Assert.That(runtime.AfterburnerActive, Is.True);
            Step(12);
            Assert.That(ship.FlightState, Is.EqualTo(FlightState.Afterburning));
            Assert.That(runtime.EnergyConsumption, Is.EqualTo(demand + runtime.ResolvedShipStats.EngineEnergyConsumption * .25));
            Assert.That(boost.Playing, Is.True);
            Assert.That(jet.GetInstanceShaderParameter("throttle").AsVector3().Y, Is.EqualTo(1));

            runtime.StartCloak("cloak", tick, 40, 360, 1, null);
            Step();
            Assert.That(runtime.IsCloaked, Is.True);
            Assert.That(runtime.AfterburnerActive, Is.False);
            Assert.That(runtime.EnergyConsumption, Is.EqualTo(demand + 40));
            Assert.That(ship.FlightState, Is.EqualTo(FlightState.Accelerating));
            runtime.Decloak(tick);
            Step();
            Assert.That(ship.FlightState, Is.EqualTo(FlightState.Afterburning));
            Assert.That(runtime.AfterburnerActive, Is.True);

            SendKey(Key.Space, false);
            Step();
            Assert.That(ship.FlightState, Is.EqualTo(FlightState.Accelerating));
            Assert.That(runtime.AfterburnerActive, Is.False);
            Assert.That(runtime.EnergyConsumption, Is.EqualTo(demand));
            Step(12);
            Assert.That(boost.Playing, Is.False);
            Assert.That(jet.GetInstanceShaderParameter("throttle").AsVector3().Y, Is.Zero);

            SendKey(Key.Space, true);
            SendKey(Key.A, true);
            Step();
            Assert.That(runtime.AfterburnerActive && jet.Visible, Is.True);
            SendKey(Key.W, false);
            Step();
            Assert.That(runtime.AfterburnerActive || jet.Visible, Is.False);
            Assert.That(runtime.EnergyConsumption, Is.EqualTo(demand));
            SendKey(Key.S, true);
            Step();
            Assert.That(runtime.AfterburnerActive || jet.Visible, Is.False);
            Assert.That(visuals.GetNode<ColorRect>("ReverseThruster0/Flame").Visible, Is.True);
            SendKey(Key.A, false);
            Step();
            Assert.That(runtime.AfterburnerActive, Is.False);
            Assert.That(runtime.EnergyConsumption, Is.EqualTo(demand));
            SendKey(Key.W, true);
            Step();
            Assert.That(ship.ShipInputState.Brake, Is.True);
            Assert.That(runtime.AfterburnerActive, Is.False);
            SendKey(Key.S, false);
            Step();
            Assert.That(runtime.AfterburnerActive && jet.Visible, Is.True);
        }
        finally
        {
            SendKey(Key.Space, false);
            SendKey(Key.W, false);
            SendKey(Key.S, false);
            SendKey(Key.A, false);
            focus.SetValue(null, focused);
        }

        static void SendKey(Key key, bool pressed)
        {
            using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = pressed };
            Input.ParseInputEvent(input);
            Input.FlushBufferedEvents();
        }
    }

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
    public void RepeatedInputSamplingReusesActionNames()
    {
        var input = new InputController();
        var focus = typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!;
        var focused = InputController.IsWindowFocused;
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            focus.SetValue(null, true);
            input.SetGameplayInputEnabled(true);
            input.SampleInput();
            Assert.That(input.IsGameplayInputAvailable, Is.True);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 120; i++) input.SampleInput();
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
        }
        finally
        {
            input.Free();
            focus.SetValue(null, focused);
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
