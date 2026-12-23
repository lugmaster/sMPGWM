using Godot;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.PlayerControllerSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WeaponSystem;
using sMPGWM.Tests.Support;

namespace sMPGWM.Tests.UiSystem;

[Category("Godot")]
public sealed class WeaponFireInputTests
{
    [Test]
    public void SkippedPredictionStepHandlesLocalActionsAndKeepsTheClickForTheNextCommand()
    {
        var focused = InputController.IsWindowFocused;
        using var context = new TestSessionContext();
        try
        {
            Focus(true);
            var world = context.GameWorld;
            world.EnrollPlayer(1, "test:prediction-input");
            world.ApproveSpawn(1, PlayerStartupData.Create());
            context.UiCanvas.GetNode<Control>("Root/Hudlayer").Hide();
            var player = context.GameSession.PlayerController;
            var network = context.GameSession.NetworkManager;
            var ship = player.PlayerSession!.ControlledShip!;
            var enemy = world.AgentSpawner.Spawn("alien_fighter", ship.GlobalPosition + Vector2.Right * 300, 0, 2);
            player.SetSessionActive(true);
            player.SampleMovementInput(network.GetNetworkEntityIndex);
            var before = ship.ShipInputState;
            using var click = new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Pressed = true,
                Position = ship.GetCanvasTransform() * (ship.GlobalPosition + Vector2.Up * 300)
            };
            player.InputController._UnhandledInput(click);
            Input.ActionPress("TargetEnemySwitch");
            Input.ActionRelease("TargetEnemySwitch");
            Input.ActionPress("EnableAutoBreaking");

            player.SampleMovementInput(network.GetNetworkEntityIndex, hasMovementStep: false);
            Assert.That(player.ShipSensorController!.ScanTarget, Is.SameAs(enemy));
            Assert.That(player.InputController.AutoBreakingEnabled, Is.Not.EqualTo(before.AutomaticBraking));
            Assert.That(ship.ShipInputState, Is.EqualTo(before));
            Assert.That(player.InputController.FirePress, Is.Null);

            player.SampleMovementInput(network.GetNetworkEntityIndex);
            Assert.That(ship.ShipInputState.FireMask, Is.EqualTo(1));
            Assert.That(ship.ShipInputState.AlignBeforeFire, Is.True);
            Assert.That(ship.ShipInputState.AimAngle, Is.EqualTo(Vector2.Up.Angle()).Within(.001));
        }
        finally
        {
            Input.ActionRelease("EnableAutoBreaking");
            Input.ActionRelease("TargetEnemySwitch");
            Focus(focused);
        }
    }

    [Test]
    public void ClickTurnsToTheWorldPointBeforeOneShotAndManualRotationFiresMidTurn()
    {
        var focused = InputController.IsWindowFocused;
        using var context = new TestSessionContext();
        try
        {
            context.GameWorld.EnrollPlayer(1, "test:fire-aim");
            context.GameWorld.ApproveSpawn(1, PlayerStartupData.Create());
            context.UiCanvas.GetNode<Control>("Root/Hudlayer").Hide();
            var player = context.GameSession.PlayerController;
            var ship = player.PlayerSession!.ControlledShip!;
            var network = context.GameSession.NetworkManager;
            var weapons = network.GameplaySimulation.WeaponSimulation;
            var session = Guid.NewGuid();
            var shots = new List<AcceptedShot>();
            weapons.Session = () => session;
            weapons.Accepted = shots.Add;
            var tick = 0L;
            void Step()
            {
                player.SampleMovementInput(network.GetNetworkEntityIndex);
                ship.Simulate(SimulationTiming.DeltaSeconds);
                weapons.Step(++tick, _ => true);
            }

            Focus(true);
            player.SetSessionActive(true);
            ship.Teleport(new(5000, 5000), 0, Vector2.Zero);
            Step();
            var target = ship.GlobalPosition + Vector2.Up * 300;
            using var click = new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Pressed = true, Position = ship.GetCanvasTransform() * target
            };
            player.InputController._UnhandledInput(click);
            Step();
            Assert.That(ship.ShipInputState.AlignBeforeFire, Is.True);
            Assert.That(ship.GlobalRotation, Is.LessThan(0));
            Assert.That(shots, Is.Empty);
            ship.GlobalPosition += Vector2.Right * 100;
            for (var i = 0; i < 60 && shots.Count == 0; i++) Step();
            Assert.That(shots, Has.Count.EqualTo(1));
            Assert.That(ship.GlobalRotation, Is.EqualTo((target - ship.GlobalPosition).Angle()).Within(.001));
            var primary = ship.EquipmentController.FindSlot("weapon_1");
            var weapon = ship.EquipmentController.EquipmentSnapshot.Slots[primary]!.WeaponRuntimeState!;
            var cooldown = weapon.NextEligibleTick;
            while (tick < cooldown) Step();
            Assert.That(ship.ShipInputState.FireMask, Is.Zero);
            Assert.That(shots, Has.Count.EqualTo(1));

            click.Position = ship.GetCanvasTransform() * (ship.GlobalPosition + Vector2.Down * 300);
            player.InputController._UnhandledInput(click);
            Step();
            player.PlayerInputPolicy.SetAbilityTargeting(true, false);
            Step();
            player.PlayerInputPolicy.SetAbilityTargeting(false, false);
            Step();
            Assert.That(ship.ShipInputState.HasAim, Is.False);
            Assert.That(ship.ShipInputState.FireMask, Is.Zero);

            ship.Teleport(new(5000, 5000), Mathf.Pi / 2, Vector2.Zero);
            var point = new Vector2(player.GetViewport().GetVisibleRect().GetCenter().X, 1);
            using var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point };
            Input.ParseInputEvent(motion);
            Input.FlushBufferedEvents();
            Input.ActionPress("RotateShip");
            Input.ActionPress("PrimaryFire");
            Step();
            Assert.That(ship.ShipInputState.HasAim, Is.True);
            Assert.That(ship.ShipInputState.AlignBeforeFire, Is.False);
            Assert.That(Mathf.Abs(Mathf.AngleDifference(ship.GlobalRotation, ship.ShipInputState.AimAngle)), Is.GreaterThan(1));
            Assert.That(shots, Has.Count.EqualTo(2));
            var direction = (shots[1].Endpoint - shots[1].Origin).Normalized();
            Assert.That(direction.Dot(ship.GlobalTransform.X), Is.GreaterThan(.99f));
            Input.ActionRelease("RotateShip");
            Step();
            Assert.That(ship.ShipInputState.AlignBeforeFire, Is.True);
            Assert.That(ship.WeaponInput.FireMask, Is.Zero);
            Input.ActionRelease("PrimaryFire");
            Step();
            Assert.That(ship.ShipInputState.FireMask, Is.Zero, "Ending sustained fire must not queue another shot.");

            ship.EquipmentController.ApplyWeaponGroupDefinition([], []);
            player.InputController._UnhandledInput(click);
            Step();
            Assert.That(ship.ShipInputState.HasAim, Is.False, "An empty fire group should not steer the ship.");
            Assert.That(ship.ShipInputState.FireMask, Is.Zero);
        }
        finally
        {
            Input.ActionRelease("RotateShip");
            Input.ActionRelease("PrimaryFire");
            Focus(focused);
        }
    }

    [TestCase(false, 0, false)]
    [TestCase(false, 0, true)]
    [TestCase(true, 0, false)]
    [TestCase(true, 0, true)]
    [TestCase(true, 1, false)]
    [TestCase(true, 1, true)]
    public void PointerCaptureSuppressesBothBindingsPreservesMovementAndRequiresRelease(bool keyboard, int slot, bool interactiveUi)
    {
        var original = KeyBindingSettings.CreateCurrentBindings();
        var previousFocus = InputController.IsWindowFocused;
        var input = new InputController();
        var policy = new PlayerInputPolicy();
        var pointerOverUi = false;
        try
        {
            ConfigureBindings(keyboard, slot);
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            Focus(true);
            policy.SetSessionActive(true);
            input.SetPointerInputFilter(() => !policy.CanUseFlightPointerActions(pointerOverUi));
            input.SetGameplayInputEnabled(true);
            FireKeys(keyboard, false);
            input.SampleInput();
            Input.ActionPress("Forwards");
            FireKeys(keyboard, true);
            input.SampleInput();
            AssertFire(input, true);
            Assert.That(input.Direction.X, Is.GreaterThan(0));

            if (interactiveUi) pointerOverUi = true;
            else policy.SetAbilityTargeting(true, false);
            input.SampleInput();
            AssertFire(input, false);
            Assert.That(input.Direction.X, Is.GreaterThan(0), "Targeting captures firing but leaves movement available.");
            if (!interactiveUi)
            {
                policy.SetAbilityTargeting(false, true);
                input.SampleInput();
                AssertFire(input, false);
                Assert.That(input.Direction.X, Is.GreaterThan(0));
            }
            pointerOverUi = false;
            policy.SetAbilityTargeting(false, false);
            input.SampleInput();
            AssertFire(input, false);
            FireKeys(keyboard, false);
            input.SampleInput();
            AssertFire(input, false);
            FireKeys(keyboard, true);
            input.SampleInput();
            AssertFire(input, true);
        }
        finally
        {
            FireKeys(keyboard, false);
            Input.ActionRelease("Forwards");
            input.Free();
            Focus(previousFocus);
            KeyBindingSettings.Apply(original);
        }
    }

    [TestCase("blocking menu")]
    [TestCase("required acknowledgement")]
    [TestCase("focus")]
    [TestCase("control")]
    public void ControlRestrictionClearsHeldKeyboardFireUntilFreshRelease(string reason)
    {
        var original = KeyBindingSettings.CreateCurrentBindings();
        var previousFocus = InputController.IsWindowFocused;
        var input = new InputController();
        var policy = new PlayerInputPolicy();
        try
        {
            ConfigureBindings(true, 1);
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(input);
            Focus(true);
            policy.CanControlPlayerChanged += input.SetGameplayInputEnabled;
            policy.SetSessionActive(true);
            input.SetPointerInputFilter(() => !policy.CanUseFlightPointerActions(false));
            FireKeys(true, false);
            input.SampleInput();
            FireKeys(true, true);
            input.SampleInput();
            AssertFire(input, true);
            SetRestriction(reason, policy, true);
            input.SampleInput();
            AssertFire(input, false);
            SetRestriction(reason, policy, false);
            input.SampleInput();
            AssertFire(input, false);
            FireKeys(true, false);
            input.SampleInput();
            FireKeys(true, true);
            input.SampleInput();
            AssertFire(input, true);
        }
        finally
        {
            policy.CanControlPlayerChanged -= input.SetGameplayInputEnabled;
            FireKeys(true, false);
            input.Free();
            Focus(previousFocus);
            KeyBindingSettings.Apply(original);
        }
    }

    private static void SetRestriction(string reason, PlayerInputPolicy policy, bool active)
    {
        switch (reason)
        {
            case "blocking menu": policy.SetHasBlockingWindow(active); break;
            case "required acknowledgement": policy.SetHasPendingAcknowledgement(active); break;
            case "focus": Focus(!active); break;
            case "control": policy.SetSessionActive(!active); break;
        }
    }

    private static void ConfigureBindings(bool keyboard, int slot)
    {
        var bindings = KeyBindingSettings.CreateDefaultBindings();
        if (keyboard)
            for (var i = 0; i < KeyBindingCatalog.Actions.Length; i++)
            {
                if (KeyBindingCatalog.Actions[i].Action == "PrimaryFire") bindings[i, slot] = new InputEventKey { PhysicalKeycode = Key.F8 };
                if (KeyBindingCatalog.Actions[i].Action == "SecondaryFire") bindings[i, slot] = new InputEventKey { PhysicalKeycode = Key.F9 };
            }
        KeyBindingSettings.Apply(bindings);
    }

    private static void FireKeys(bool keyboard, bool pressed)
    {
        if (keyboard)
        {
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.F8, Keycode = Key.F8, Pressed = pressed });
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.F9, Keycode = Key.F9, Pressed = pressed });
        }
        else
        {
            Input.ParseInputEvent(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed });
            Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.V, Keycode = Key.V, Pressed = pressed });
        }
        Input.FlushBufferedEvents();
    }

    private static void Focus(bool value) => typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, value);

    private static void AssertFire(InputController input, bool expected)
    {
        Assert.That(input.PrimaryFirePressed, Is.EqualTo(expected));
        Assert.That(input.SecondaryFirePressed, Is.EqualTo(expected));
    }
}
