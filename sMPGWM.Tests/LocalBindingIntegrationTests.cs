using Godot;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using GameConfigSystem = sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.HudSystem;
using sMPGWM.Scripts.UiSystem.OverlayMenuSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.WorldSystem;
namespace sMPGWM.Tests;
[Category("Godot")]
public sealed class LocalBindingIntegrationTests
{
    [Test]
    public void ShieldBlockFollowsHotbarPressReleaseAndCancellation()
    {
        WithHost((session, _, canvas) =>
        {
            var player = session.PlayerController;
            var input = player.InputController;
            var owner = player.PlayerSession!;
            var ship = owner.ControlledShip!;
            var runtime = ship.ShipRuntime;
            var network = session.NetworkManager;
            var sync = network.SynchronizationCoordinator!;
            var entity = network.GetNetworkEntityIndex(ship.EntityId);
            var equipment = ship.EquipmentController;
            var slot = equipment.FindSlot("shield_generator");
            Support.ItemFixture.MoveAway(equipment.ItemStore, equipment.ItemContainer, slot);
            Support.ItemFixture.Place(equipment.ItemStore, equipment.ItemContainer, slot, "shield_blocker");
            runtime.SetShieldCurrent(runtime.Shield.Capacity);
            session.ItemHotbarController.InitializeEquipmentAbilities();
            var icon = canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl.Icons[0];
            Assert.That(icon.ActionMode, Is.EqualTo(BaseButton.ActionModeEnum.Press));
            Assert.That(icon.Display.Tooltip, Does.Contain("Hold").And.Contain("25 energy/s").And.Not.Contain("0 s"));
            Assert.That(icon.Display.Tooltip, Does.Contain("Acceleration and braking").And.Contain("Turn speed")
                .And.Contain("50% of normal").And.Contain("Cannot fire"));
            Assert.That(session.ItemHotbarController.Entries[0], Is.EqualTo(
                new EquipmentAbilityHotbarBinding("shield_generator", "shieldBlock")));
            using var press = new InputEventKey { Keycode = Key.Q, PhysicalKeycode = Key.Q, Pressed = true };
            using var release = new InputEventKey { Keycode = Key.Q, PhysicalKeycode = Key.Q, Pressed = false };
            using var mouseDown = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true };
            using var mouseUp = new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false };
            using var space = new InputEventKey { Keycode = Key.Space, PhysicalKeycode = Key.Space, Pressed = true };
            using var enter = new InputEventKey { Keycode = Key.Enter, PhysicalKeycode = Key.Enter, Pressed = true };
            void Step(int count = 1)
            {
                for (var i = 0; i < count; i++) sync._PhysicsProcess(1d / 60);
            }

            input._UnhandledInput(press);
            input._UnhandledInput(press);
            Assert.That(network.GameplaySimulation.AbilityCommandProcessor.Count, Is.EqualTo(1));
            try
            {
                input._Notification((int)Node.NotificationWMWindowFocusOut);
                Step();
                Assert.That(runtime.IsBlocking, Is.False, "Focus loss before host confirmation must cancel the queued press.");
            }
            finally
            {
                typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            }
            Step(5);
            input._UnhandledInput(press);
            Step();
            Assert.That(runtime.IsBlocking, Is.True);
            Assert.That(icon.Disabled, Is.True);
            Assert.That(icon.DisplayModulate, Is.EqualTo(Colors.White));
            var energy = runtime.Energy.Current;
            network.QueueAbilityRelease(1, sync.SessionWireIdentity, 2, entity, owner.ControlGeneration + 1);
            network.QueueAbilityRelease(1, sync.SessionWireIdentity, 1, entity, owner.ControlGeneration);
            input._Input(mouseUp);
            Step();
            Assert.That(runtime.IsBlocking, Is.True, "Unrelated input and stale release commands must be ignored.");
            Assert.That(runtime.Energy.Current, Is.LessThan(energy));
            input._Input(release);
            network.QueueAbilityRelease(1, sync.SessionWireIdentity, 2, entity, owner.ControlGeneration);
            Step();
            Assert.That(runtime.IsBlocking, Is.False, "Release must not be rate limited.");
            Assert.That(icon.Disabled, Is.False);
            Step(4);
            input._Input(mouseDown);
            icon.EmitSignal(Button.SignalName.Pressed);
            input._Input(space);
            space.Pressed = false;
            input._Input(space);
            Step();
            Assert.That(runtime.IsBlocking, Is.True, "Releasing afterburner must not release a HUD mouse hold.");
            input._Input(mouseUp);
            Step(6);
            Assert.That(runtime.IsBlocking, Is.False);
            input._Input(enter);
            icon.EmitSignal(Button.SignalName.Pressed);
            input._Input(mouseDown);
            input._Input(mouseUp);
            Step();
            Assert.That(runtime.IsBlocking, Is.True, "Releasing the mouse must not release a focused HUD key hold.");
            enter.Pressed = false;
            input._Input(enter);
            Step(6);
            Assert.That(runtime.IsBlocking, Is.False);
            input._UnhandledInput(press);
            Step();
            Assert.That(runtime.IsBlocking, Is.True);
            player.PlayerInputPolicy.SetHasBlockingWindow(true);
            Step(6);
            Assert.That(runtime.IsBlocking, Is.False);
            player.PlayerInputPolicy.SetHasBlockingWindow(false);
            input._UnhandledInput(press);
            Step();
            Assert.That(runtime.IsBlocking, Is.True);
            Assert.That(runtime.TrySpendEnergy(runtime.Energy.Current), Is.True);
            Step(12);
            Assert.That(runtime.Energy.Current, Is.GreaterThan(0));
            Assert.That(runtime.IsBlocking, Is.False, "Recharging while held must not reactivate block.");
            input._Input(release);
            input._UnhandledInput(press);
            Step();
            Assert.That(runtime.IsBlocking, Is.True);
            try
            {
                input._Notification((int)Node.NotificationWMWindowFocusOut);
                Step();
                Assert.That(runtime.IsBlocking, Is.False);
            }
            finally
            {
                typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            }
        });
    }

    [Test]
    public void ShipBeforeItemBaselineDoesNotBindPresentationOrAllowItemActions()
    {
        var parent = new Node();
        var world = new Node2D();
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        parent.AddChild(world);
        parent.AddChild(canvas);
        var errors = new List<string>();
        var coordinator = new SessionCoordinator(() => { }, errors.Add, error => errors.Add(error.Message), (_, _) => { });
        GameSession? session = null;
        try
        {
            coordinator.SessionInitialization.PrepareDefinitions(GameConfigSystem.GameConfig.EnsureCompatibilityData);
            coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
            coordinator.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                new(NetworkRole.Client, NetworkType.Lan, 10, 1000), coordinator));
            Assert.That(session!.NetworkManager.GameWorld.ItemStore.IsEmpty, Is.True);
            Assert.That(session.ItemHotbarController.IsBound, Is.False);
            session.NetworkManager.GameWorld.BindLocalPeer(1);
            session.NetworkManager.GameWorld.ApproveSpawn(1, new("fighter"));
            var ship = session.PlayerController.PlayerSession!.ControlledShip!;
            new StartLoadout().Equip(ship, ship.InventoryController);
            Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_1")], Is.Not.Null);
            Assert.That(session.NetworkManager.ItemBaselineReady, Is.False);
            Assert.That(session.ItemHotbarController.IsBound, Is.False);
            Assert.That(CanvasBinding(canvas, "_inventory"), Is.Null);
            Assert.That(CanvasBinding(canvas, "_equipment"), Is.Null);
            Assert.That(CanvasBinding(canvas, "_hotbar"), Is.Null);
            Assert.That(CanvasBinding(canvas, "_transfers"), Is.Null);
            var transfers = (InventoryEquipmentTransferService)typeof(sMPGWM.Scripts.PlayerControllerSystem.PlayerController)
                .GetField("_transfer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session.PlayerController)!;
            Assert.That(transfers.Ready, Is.False);
            Assert.That(transfers.OpenEditSession(), Is.Zero);
            session.ItemHotbarController.SetEditSession(42);
            Assert.That(session.ItemHotbarController.Clear(42, session.ItemHotbarController.Revision, 0), Is.EqualTo(HotbarResult.InvalidSession));
            Assert.That(session.ItemHotbarController.Activate(0, _ => Assert.Fail("Unbound action activated."),
                _ => Assert.Fail("Unbound item activated.")), Is.EqualTo(HotbarResult.Unavailable));
            Assert.That(errors, Is.Empty);
        }
        finally
        {
            coordinator.Stop();
            parent.Free();
        }
    }

    [TestCase("health_kit", false)]
    [TestCase("shield_kit", false)]
    [TestCase("energy_kit", false)]
    [TestCase("weapon_kit", false)]
    [TestCase("mining_kit", false)]
    [TestCase("repair_drone", true)]
    [TestCase("disrupter_drone", true)]
    public void OnlyDronesOpenTheShipPicker(string id, bool selectTarget)
    {
        WithHost((session, world, canvas) =>
        {
            var ship = session.PlayerController.PlayerSession!.ControlledShip!;
            var equipment = ship.EquipmentController;
            var inventory = ship.InventoryController;
            Assert.That(inventory.ItemStore.CreateItems(inventory.ItemContainer, id, 1), Is.EqualTo(InventoryResult.Success));
            Assert.That(equipment.SetConsumable(id, true, equipment.Revision), Is.EqualTo(TransferResult.Success));
            var slot = 0;
            while (slot < inventory.Capacity && inventory.InventorySnapshot.Slots[slot]?.DefinitionId != id) slot++;
            Assert.That(slot, Is.LessThan(inventory.Capacity));
            var item = inventory.InventorySnapshot.Slots[slot]!;
            var quantity = item.Count;
            if (id == "health_kit") ship.ShipRuntime.SetHealthCurrent(10);
            if (id == "shield_kit") ship.ShipRuntime.SetShieldCurrent(10);
            if (id == "energy_kit") ship.ShipRuntime.TrySpendEnergy(ship.ShipRuntime.Energy.Current);
            var hotbar = session.ItemHotbarController;
            var transfers = (InventoryEquipmentTransferService)CanvasBinding(canvas, "_transfers")!;
            var edit = transfers.OpenEditSession();
            hotbar.SetEditSession(edit);
            Assert.That(hotbar.Assign(new(edit, hotbar.Revision, 0, ItemCellAddress.Inventory(slot), item.Id,
                inventory.Revision, equipment.Revision)), Is.EqualTo(HotbarResult.Success));
            var targeting = world.GetNode<AbilityTargetingController>("AbilityTargeting");
            Assert.That(hotbar.Activate(0, _ => Assert.Fail(), request => targeting.Begin((ConsumableHotbarBinding)request.Binding)),
                Is.EqualTo(HotbarResult.Success));
            Assert.That(targeting.IsTargeting, Is.EqualTo(selectTarget));
            if (selectTarget)
            {
                targeting.Cancel();
                Assert.That(session.NetworkManager.GameplaySimulation.AbilityCommandProcessor.Count, Is.Zero);
                return;
            }
            session.NetworkManager.SynchronizationCoordinator!._PhysicsProcess(1d / 60);
            Assert.That(inventory.InventorySnapshot.Slots[slot]?.Count ?? 0, Is.EqualTo(quantity - 1));
            if (id is "weapon_kit" or "mining_kit")
                Assert.That(ship.ShipRuntime.ActiveBehaviours[0].DefinitionId, Is.EqualTo(item.GetAbility(0).AbilityId));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public void OrbCanLaunchIntoEmptySpaceAndDetonateWithoutAnotherClick(bool immediate)
    {
        WithHost((session, world, canvas) =>
        {
            var owner = session.PlayerController.PlayerSession!;
            var ship = owner.ControlledShip!;
            var inventory = ship.InventoryController;
            var equipment = ship.EquipmentController;
            const string key = "hightech_slot_2";
            var amplifier = Support.ItemFixture.Place(inventory.ItemStore, equipment.ItemContainer,
                equipment.FindSlot(key), "psionic_amplifier");
            var slot = 0;
            while (slot < inventory.Capacity && inventory.InventorySnapshot.Slots[slot] != null) slot++;
            Assert.That(slot, Is.LessThan(inventory.Capacity));
            var runtime = Support.ItemFixture.Place(inventory.ItemStore, inventory.ItemContainer, slot,
                "psionic_runtime_disruptive_explosion");
            Assert.That(owner.Transfer(new(0, ItemCellAddress.Inventory(slot), runtime.Id, ItemCellAddress.Equipment(key),
                amplifier.Id, inventory.Revision, equipment.Revision, RuntimeSlot: 0), 0), Is.EqualTo(TransferResult.Success));
            var hotbar = session.ItemHotbarController;
            var transfers = (InventoryEquipmentTransferService)CanvasBinding(canvas, "_transfers")!;
            var edit = transfers.OpenEditSession();
            hotbar.SetEditSession(edit);
            Assert.That(hotbar.Assign(new(edit, hotbar.Revision, 0, ItemCellAddress.Equipment(key), amplifier.Id,
                inventory.Revision, equipment.Revision)), Is.EqualTo(HotbarResult.Success));
            for (var tick = 1; tick <= 120; tick++) ship.ShipRuntime.AdvanceResources(tick);

            var network = session.NetworkManager;
            var commands = network.GameplaySimulation.AbilityCommandProcessor;
            var targeting = world.GetNode<AbilityTargetingController>("AbilityTargeting");
            var binding = (EquipmentAbilityHotbarBinding)hotbar.Entries[0]!;
            targeting.Begin(binding);
            Assert.That(targeting.IsTargeting, Is.True);
            var destination = ship.GlobalPosition + Vector2.Right * 300;
            Assert.That(ShipTargetPicker.Pick(network.GameWorld, destination), Is.Null);
            using var click = new InputEventMouseButton
            {
                Pressed = true, ButtonIndex = MouseButton.Left,
                Position = ship.GetCanvasTransform() * destination
            };
            targeting._UnhandledInput(click);
            Assert.That(targeting.IsTargeting, Is.False);
            Assert.That(commands.Count, Is.EqualTo(1));
            void Process(long tick) => commands.Step(tick, network.GameWorld, network.AbilityRuntime, _ => true,
                (_, _, result) => Assert.That(result, Is.EqualTo(AbilityActivationResult.Accepted)));
            var icon = canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl.Icons[0];
            var ability = GameplayDefinitions.Current.AbilityDefinitions.GetById(binding.AbilityId);
            if (!immediate)
            {
                Process(121);
                Assert.That(network.GameWorld.Orbs[0].Active, Is.True);
                Assert.That(icon.Icon, Is.SameAs(ability.ActiveIcon!.IconTexture));
                Assert.That(icon.GetNode<Label>("Cooldown").Text, Is.Empty);
                targeting._Process(0);
                Assert.That(ship.ShipRuntime.TrySpendEnergy(ship.ShipRuntime.Energy.Current), Is.True);
            }
            targeting.Begin(binding);
            Assert.That(targeting.IsTargeting, Is.False);
            Assert.That(commands.Count, Is.EqualTo(immediate ? 2 : 1));
            Process(122);
            Assert.That(network.GameWorld.Orbs[0].Destination.IsEqualApprox(destination), Is.True);
            Assert.That(network.GameWorld.Orbs[0].DetonationTick, Is.EqualTo(122));
            Assert.That(icon.Icon, Is.SameAs(ability.Icon!.IconTexture));
            Assert.That(icon.GetNode<Label>("Cooldown").Text, Is.Not.Empty);
        });
    }

    [Test]
    public void MiningHotbarWaitsForAnAsteroidClickAndSelectsItWithoutFiringWeapons()
    {
        WithHost((session, scene, canvas) =>
        {
            using var preparation = new Support.SynchronousAsteroidPreparation();
            var player = session.PlayerController;
            var ship = player.PlayerSession!.ControlledShip!;
            var sensors = player.ShipSensorController!;
            var world = session.NetworkManager.GameWorld;
            var assets = AsteroidRuntimeTestData.Assets();
            var family = assets.Definitions.Fields[0].Families[0].FamilyIndex;
            var index = assets.Definitions.Families[family].AppearanceIndices[0];
            var near = new AsteroidInstanceRecord(1, 1, index, ship.GlobalPosition + Vector2.Up * 220, 0);
            var far = new AsteroidInstanceRecord(2, 1, index, ship.GlobalPosition + Vector2.Right * 800, 0);
            world.ClearAsteroids();
            world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 3,
                [new AsteroidFieldRecord(1, 0, ship.GlobalPosition, 2) { Radius = 1500 }], [near, far]));
            world._Process(0);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
            var points = assets.Appearances[index].Polygons[0];
            var hit = Vector2.Zero;
            foreach (var point in points) hit += point;
            hit /= points.Length;

            var equipment = ship.EquipmentController;
            const string key = "tool_1";
            var module = Support.ItemFixture.Place(world.ItemStore, equipment.ItemContainer, equipment.FindSlot(key), "mining_laser_mk1");
            var hotbar = session.ItemHotbarController;
            var edit = ((InventoryEquipmentTransferService)CanvasBinding(canvas, "_transfers")!).OpenEditSession();
            hotbar.SetEditSession(edit);
            Assert.That(hotbar.Assign(new(edit, hotbar.Revision, 0, ItemCellAddress.Equipment(key), module.Id,
                ship.InventoryController.Revision, equipment.Revision)), Is.EqualTo(HotbarResult.Success));
            var icon = canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl.Icons[0];
            var targeting = scene.GetNode<AbilityTargetingController>("AbilityTargeting");
            var tools = session.NetworkManager.GameplaySimulation.ToolSimulation;
            using var click = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Left };
            void Click(Vector2 point)
            {
                click.Position = ship.GetCanvasTransform() * point;
                targeting._UnhandledInput(click);
            }

            icon.EmitSignal(Button.SignalName.Pressed);
            Assert.That(targeting.IsTargeting, Is.True);
            Assert.That(player.PlayerInputPolicy.CanUseFlightPointerActions(false), Is.False);
            var preview = targeting.GetChild<AbilityTargetOverlay>(-1);
            Assert.That(preview.UpdatePointer(null, ship.GlobalPosition, 0), Is.EqualTo(CursorKind.Disabled));
            Click(ship.GlobalPosition);
            Assert.That(sensors.SelectedTarget, Is.Null);
            Assert.That(preview.UpdatePointer(null, far.Position + hit, 0), Is.EqualTo(CursorKind.Disabled));
            Click(far.Position + hit);
            Assert.That(sensors.SelectedTarget?.Asteroid, Is.SameAs(far));
            Assert.That(preview.UpdatePointer(null, near.Position + hit, 0), Is.EqualTo(CursorKind.LightBlueCrosshair));
            ship.Velocity = Vector2.Right;
            Assert.That(preview.CheckMiningClick(near.Position + hit, out var hovered, out _), Is.Not.Null);
            Assert.That(hovered, Is.SameAs(near));
            Assert.That(preview.UpdatePointer(null, near.Position + hit, 0), Is.EqualTo(CursorKind.Disabled));
            Click(near.Position + hit);
            Assert.That(targeting.IsTargeting, Is.True);
            ship.Velocity = Vector2.Zero;
            tools.PrepareEnergy(1, _ => true);
            Assert.That(ship.ShipRuntime.MiningActive, Is.False);

            sensors.SelectAt(ship.GlobalPosition);
            Assert.That(preview.UpdatePointer(null, far.Position + hit, 0), Is.EqualTo(CursorKind.Disabled));
            Click(near.Position + hit);
            Assert.That(targeting.IsTargeting, Is.False);
            Assert.That(sensors.SelectedTarget?.Asteroid, Is.SameAs(near));
            Assert.That(sensors.SelectedTarget?.AsteroidGeneration, Is.EqualTo(world.GetAsteroidFieldGeneration(1)));
            tools.PrepareEnergy(2, _ => true);
            Assert.That(ship.ShipRuntime.MiningActive, Is.True);
            Assert.That(ship.ShipRuntime.MiningTarget.Id, Is.EqualTo(near.InstanceId));
            icon.EmitSignal(Button.SignalName.Pressed);
            tools.PrepareEnergy(3, _ => true);
            Assert.That(ship.ShipRuntime.MiningActive, Is.False);
            Assert.That(targeting.IsTargeting, Is.False);

            icon.EmitSignal(Button.SignalName.Pressed);
            using var cancel = new InputEventMouseButton { Pressed = true, ButtonIndex = MouseButton.Right };
            targeting._Input(cancel);
            Assert.That(targeting.IsTargeting, Is.False);
            Assert.That(player.PlayerInputPolicy.CanUseFlightPointerActions(false), Is.True);
        });
    }

    [Test]
    public void EscapeCancelsHotbarTargetingBeforeOpeningMainMenu()
    {
        WithHost((session, world, canvas) =>
        {
            var ship = session.PlayerController.PlayerSession!.ControlledShip!;
            var equipment = ship.EquipmentController;
            const string slot = "hightech_slot_2";
            var module = Support.ItemFixture.Place(ship.InventoryController.ItemStore, equipment.ItemContainer,
                equipment.FindSlot(slot), "short_range_teleporter");
            var hotbar = session.ItemHotbarController;
            var transfers = (InventoryEquipmentTransferService)CanvasBinding(canvas, "_transfers")!;
            var edit = transfers.OpenEditSession();
            hotbar.SetEditSession(edit);
            Assert.That(hotbar.Assign(new(edit, hotbar.Revision, 0, ItemCellAddress.Equipment(slot), module.Id,
                ship.InventoryController.Revision, equipment.Revision)), Is.EqualTo(HotbarResult.Success));

            var targeting = world.GetNode<AbilityTargetingController>("AbilityTargeting");
            canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl.Icons[0].EmitSignal(Button.SignalName.Pressed);
            Assert.That(targeting.IsTargeting, Is.True);

            var viewport = canvas.GetViewport();
            using var escape = new InputEventKey { Keycode = Key.Escape, PhysicalKeycode = Key.Escape, Pressed = true };
            viewport.PushInput(escape, true);
            Assert.That(targeting.IsTargeting, Is.False);
            Assert.That(canvas.HasBlockingWindow, Is.False);
            Assert.That(session.PlayerController.PlayerInputPolicy.CanControlPlayer, Is.True);
            escape.Pressed = false;
            viewport.PushInput(escape, true);
            escape.Pressed = true;
            viewport.PushInput(escape, true);
            Assert.That(canvas.GetNode("%MenuHost/WindowScroll/WindowRow").GetChild(-1), Is.TypeOf<MainMenu>());
        });
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CloakRemainsSelectableWhileChargingAndUpdatesOnManualOrAutomaticDecloak(bool depleteEnergy)
    {
        WithHost((session, _, canvas) =>
        {
            var ship = session.PlayerController.PlayerSession!.ControlledShip!;
            var runtime = ship.ShipRuntime;
            var equipment = ship.EquipmentController;
            const string slot = "hightech_slot_2";
            var module = Support.ItemFixture.Place(ship.InventoryController.ItemStore, equipment.ItemContainer,
                equipment.FindSlot(slot), "cloaking_device");
            var hotbar = session.ItemHotbarController;
            var transfers = (InventoryEquipmentTransferService)CanvasBinding(canvas, "_transfers")!;
            var edit = transfers.OpenEditSession();
            hotbar.SetEditSession(edit);
            Assert.That(hotbar.Assign(new(edit, hotbar.Revision, 0, ItemCellAddress.Equipment(slot), module.Id,
                ship.InventoryController.Revision, equipment.Revision)), Is.EqualTo(HotbarResult.Success));
            var source = AbilitySource.Equipment(slot, checked((long)module.Id.Value));
            var icon = canvas.GetNode<PlayerHud>("%PlayerHud").HotbarControl.Icons[0];
            var cloak = GameplayDefinitions.Current.AbilityDefinitions.GetById("cloak");
            Assert.That(icon.Icon, Is.SameAs(cloak.Icon!.IconTexture));
            Assert.That(cloak.ActiveIcon!.IconTexture, Is.Not.SameAs(icon.Icon));
            Assert.That(hotbar.Resolve(0).Available, Is.True);
            Assert.That(runtime.TrySpendEnergy(runtime.Energy.Current), Is.True);
            Assert.That(ship.RequestAbility(session.NetworkManager.AbilityRuntime, "cloak", source, ship, 1),
                Is.EqualTo(AbilityActivationResult.InsufficientEnergy));
            Assert.That(icon.Icon, Is.SameAs(cloak.Icon.IconTexture));
            var required = module.GetAbility(0).EnergyCost + 1;
            var tick = runtime.AuthoritativeTick;
            var deadline = tick + 10 * SimulationTiming.StepsPerSecond;
            while (runtime.Energy.Current < required && tick < deadline) runtime.AdvanceResources(++tick);
            Assert.That(runtime.Energy.Current, Is.GreaterThanOrEqualTo(required));
            Assert.That(hotbar.Resolve(0).Available, Is.True);
            Assert.That(ship.RequestAbility(session.NetworkManager.AbilityRuntime, "cloak", source, ship, ++tick),
                Is.EqualTo(AbilityActivationResult.Accepted));
            Assert.That(icon.Icon, Is.SameAs(cloak.ActiveIcon.IconTexture));
            Assert.That(icon.GetNode<Label>("Cooldown").Text, Is.Empty);
            Assert.That(runtime.TrySpendEnergy(runtime.Energy.Current - 1), Is.True);
            Assert.That(runtime.IsCloaked, Is.True);
            Assert.That(hotbar.Resolve(0).Available, Is.True);
            if (depleteEnergy)
                Assert.That(runtime.TrySpendEnergy(runtime.Energy.Current), Is.True);
            else
            {
                Assert.That(ship.RequestAbility(session.NetworkManager.AbilityRuntime, "cloak", source, ship, ++tick),
                    Is.EqualTo(AbilityActivationResult.Accepted));
                Assert.That(runtime.Energy.Current, Is.EqualTo(1).Within(1e-8));
            }
            Assert.That(runtime.IsCloaked, Is.False);
            Assert.That(hotbar.Resolve(0).Available, Is.False);
            Assert.That(icon.Icon, Is.SameAs(cloak.Icon.IconTexture));
            Assert.That(icon.GetNode<TextureProgressBar>("CooldownSweep").Ratio, Is.EqualTo(1));
            runtime.AdvanceResources(runtime.AbilityDeadline("cloak", source) - module.GetAbility(0).CooldownTicks / 2);
            var timer = icon.GetNode<Label>("Cooldown");
            timer._Process(0);
            Assert.That(timer.Text, Is.EqualTo("3s"));
            Assert.That(icon.GetNode<TextureProgressBar>("CooldownSweep").Ratio, Is.EqualTo(.5));
        });
    }

    [Test]
    public void ShipDeathDisablesAbilitiesAndDetachmentClearsPresentation()
    {
        WithHost((session, world, canvas) =>
        {
            var owner = session.PlayerController.PlayerSession!;
            var ship = owner.ControlledShip!;
            var module = Support.ItemFixture.Place(ship.InventoryController.ItemStore, ship.EquipmentController.ItemContainer,
                ship.EquipmentController.FindSlot("hightech_slot_2"), "short_range_teleporter");
            var originalInventory = ship.InventoryController.InventorySnapshot;
            var hotbar = (ItemHotbarController)typeof(UiCanvas).GetField("_hotbar", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas)!;
            var transfers = (InventoryEquipmentTransferService)typeof(UiCanvas).GetField("_transfers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas)!;
            var targeting = world.GetNode<AbilityTargetingController>("AbilityTargeting");
            var slot = ItemCellAddress.Equipment("hightech_slot_2");
            var edit = transfers.OpenEditSession();
            hotbar.SetEditSession(edit);
            Assert.That(hotbar.Assign(new(edit, hotbar.Revision, 0, slot, module.Id, owner.InventoryController!.Revision, ship.EquipmentController.Revision)), Is.EqualTo(HotbarResult.Success));
            var selection = ship.AbilitySelection.Entries;
            Assert.That(selection, Has.Count.EqualTo(1));
            var binding = (EquipmentAbilityHotbarBinding)hotbar.Entries[0]!;
            targeting.Begin(binding);
            Assert.That(targeting.IsTargeting, Is.True);
            Assert.That(session.PlayerController.PlayerInputPolicy.IsContextAvailable(InputContext.AbilityTargeting), Is.True);
            Assert.That(session.PlayerController.PlayerInputPolicy.IsContextAvailable(InputContext.Flight), Is.True);
            Assert.That(session.PlayerController.PlayerInputPolicy.CanUseFlightPointerActions(false), Is.False);
            var equipmentBeforeDeath = ship.EquipmentController.EquipmentSnapshot;
            Assert.That(ship.ShipRuntime.SetHealthCurrent(0), Is.True);
            Assert.That(owner.ControlledShip, Is.SameAs(ship));
            Assert.That(ship.InventoryController.InventorySnapshot, Is.SameAs(originalInventory));
            Assert.That(ship.EquipmentController.EquipmentSnapshot, Is.SameAs(equipmentBeforeDeath));
            Assert.That(ship.AbilitySelection.Entries, Is.SameAs(selection));
            Assert.That(CanvasBinding(canvas, "_inventory"), Is.SameAs(ship.InventoryController));
            Assert.That(CanvasBinding(canvas, "_equipment"), Is.SameAs(ship.EquipmentController));
            Assert.That(hotbar.IsBound, Is.True);
            Assert.That(hotbar.Resolve(0).Available, Is.False);
            Assert.That(hotbar.Activate(0, _ => Assert.Fail("Dead ship action activated."), _ => Assert.Fail("Dead ship ability activated.")), Is.EqualTo(HotbarResult.Unavailable));
            owner.AssignShip(null);
            owner.AssignShip(null);
            Assert.That(targeting.IsTargeting, Is.False);
            Assert.That(hotbar.IsBound, Is.False);
            Assert.That(ship.AbilitySelection.Entries, Is.SameAs(selection));
            Assert.That(CanvasBinding(canvas, "_hotbar"), Is.Null);
            Assert.That(CanvasBinding(canvas, "_equipment"), Is.Null);
            Assert.That(CanvasBinding(canvas, "_inventory"), Is.Null);
            Assert.That(transfers.Ready, Is.False);
            Assert.That(transfers.OpenEditSession(), Is.Zero);
            Assert.That(transfers.Transfer(new(edit, slot, module.Id, ItemCellAddress.Inventory(0), null,
                ship.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(TransferResult.InvalidSession));
            var staleNotifications = 0;
            void OnHotbarChanged() => staleNotifications++;
            hotbar.Changed += OnHotbarChanged;
            Assert.That(ship.InventoryController.ItemStore.CreateItems(ship.InventoryController.ItemContainer, "lithium_ore", 1), Is.EqualTo(InventoryResult.Success));
            ship.ReleaseEquipment();
            Assert.That(staleNotifications, Is.Zero, "Detached containers must not notify the local hotbar.");
            hotbar.Changed -= OnHotbarChanged;
        });
    }

    private static void WithHost(Action<GameSession, Node2D, UiCanvas> exercise)
    {
        var parent = new Node();
        var world = new Node2D();
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        parent.AddChild(world);
        parent.AddChild(canvas);
        var errors = new List<string>();
        var coordinator = new SessionCoordinator(() => { }, errors.Add, e => errors.Add(e.Message), (_, _) => { });
        using var socket = new UdpClient(0);
        var port = ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
        socket.Close();
        GameSession? session = null;
        try
        {
            coordinator.SessionInitialization.PrepareDefinitions(GameConfigSystem.GameConfig.EnsureCompatibilityData);
            coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
            coordinator.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                new(NetworkRole.Host, NetworkType.Lan, 10, 1000, Port: port)
                {
                    AsteroidLayout = new AsteroidFieldLayout(0, 1, [], []), Population = DevelopmentWorldFixture.Create(false, false, 0)
                }, coordinator));
            session!.NetworkManager.CreateNetwork();
            Assert.That(errors, Is.Empty);
            session.PlayerController.SetSessionActive(true);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            exercise(session, world, canvas);
            Assert.That(errors, Is.Empty);
            coordinator.Stop();
            coordinator.Stop();
            Assert.That(session.ItemHotbarController.IsBound, Is.False);
            Assert.That(CanvasBinding(canvas, "_hotbar"), Is.Null);
        }
        finally
        {
            coordinator.Stop();
            parent.Free();
        }
    }
    private static object? CanvasBinding(UiCanvas canvas, string field) =>
        typeof(UiCanvas).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas);
}
