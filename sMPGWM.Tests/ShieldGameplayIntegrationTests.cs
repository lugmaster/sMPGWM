using Godot;
using System.Reflection;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem;
using sMPGWM.Scripts.UiSystem.HudSystem.Hotbar;
using sMPGWM.Scripts.UtilitySystem.Mocks;
using sMPGWM.Scripts.UtilitySystem.UiComponents;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class ShieldGameplayIntegrationTests
{
    [Test]
    public void HostAdmissionRefreshDuplicateAndExpiryUseNormalSession()
    {
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        var parent = new Node();
        var world = new Node2D();
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        root.AddChild(parent);
        parent.AddChild(world);
        parent.AddChild(canvas);
        var errors = new List<string>();
        var coordinator = new SessionCoordinator(() => { }, errors.Add, e => errors.Add(e.Message), (_, _) => { });
        GameSession? session = null;
        using var socket = new System.Net.Sockets.UdpClient(0);
        var port = ((System.Net.IPEndPoint)socket.Client.LocalEndPoint!).Port;
        socket.Close();
        try
        {
            coordinator.SessionInitialization.PrepareDefinitions(sMPGWM.Scripts.GameConfigSystem.GameConfig.EnsureCompatibilityData);
            coordinator.SessionInitialization.PrepareAsteroidAssets((_, _) => Task.CompletedTask).GetAwaiter().GetResult();
            coordinator.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                new(NetworkRole.Host, NetworkType.Lan, 10, 1000, Port: port) { AsteroidLayout = new AsteroidFieldLayout(0, 1, [], []) }, coordinator));
            session!.NetworkManager.CreateNetwork();
            Assert.That(errors, Is.Empty);
            session.PlayerController.SetSessionActive(true);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            var network = session.NetworkManager;
            var sync = network.SynchronizationCoordinator!;
            var ship = session.PlayerController.PlayerSession!.ControlledShip!;
            var items = session.PlayerController.PlayerSession!;
            ship.InventoryController.ItemStore.CreateItems(ship.InventoryController.ItemContainer, "electromagnetic_deflector", 1);
            var generatorIndex = -1;
            for (var i = 0; i < ship.InventoryController.Capacity; i++)
                if (ship.InventoryController.InventorySnapshot.Slots[i]?.DefinitionId == "electromagnetic_deflector") { generatorIndex = i; break; }
            Assert.That(generatorIndex, Is.GreaterThanOrEqualTo(0));
            var generator = ship.InventoryController.InventorySnapshot.Slots[generatorIndex]!;
            var starterIndex = ship.EquipmentController.FindSlot("shield_generator");
            var starter = ship.EquipmentController.EquipmentSnapshot.Slots[starterIndex]!;
            var emptyIndex = 0;
            while (ship.InventoryController.InventorySnapshot.Slots[emptyIndex] != null) emptyIndex++;
            Assert.That(ship.InventoryController.ItemStore.TransferItem(starter.Id, new(ship.EquipmentController.ItemContainer.Id, starterIndex),
                new(ship.InventoryController.ItemContainer.Id, emptyIndex), ship.EquipmentController.Revision, ship.InventoryController.Revision), Is.EqualTo(TransferResult.Success));
            Assert.That(ship.AbilitySet.Contains("shieldRecharge"), Is.False);
            using var transfers = new InventoryEquipmentTransferService(ship.InventoryController, ship.EquipmentController);
            transfers.SetAuthority(network.RequestItemTransfer);
            var edit = transfers.OpenEditSession();
            var slot = ItemCellAddress.Equipment("shield_generator");
            Assert.That(transfers.Transfer(new(edit, ItemCellAddress.Inventory(generatorIndex), generator.Id, slot, null,
                ship.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(TransferResult.Pending));
            sync._PhysicsProcess(1d / 60);
            Assert.That(ship.AbilitySet.Contains("shieldRecharge"), Is.True);
            var regeneration = ((ShieldGeneratorItemDefinition)generator.ItemDefinition).ShieldRegenerationPerSecond / 60;
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(regeneration).Within(.000001), "Reinstallation only permits one tick of regeneration.");
            for (var i = 0; i < 300; i++) sync._PhysicsProcess(1d / 60);
            ship.ShipRuntime.SetShieldCurrent(40);
            using var hotbar = new ItemHotbarController(ship.InventoryController, ship.EquipmentController, transfers);
            hotbar.SetEditSession(edit);
            Assert.That(hotbar.Assign(new(edit, hotbar.Revision, 0, slot, generator.Id, ship.InventoryController.Revision,
                ship.EquipmentController.Revision)), Is.EqualTo(HotbarResult.Success));
            network.RequestAbilitySelection(hotbar.CaptureAbilitySelection(), hotbar.CaptureToolSelection());
            canvas.BindHotbar(hotbar, System.Array.Empty<IconDefinition>());
            var view = canvas.GetNode<HotbarControl>("%PlayerHud/HotbarAnchor/HotbarControl");
            Assert.That(view.Icons[0].Icon, Is.SameAs(GameplayDefinitions.Current.AbilityDefinitions.GetById("shieldRecharge").Icon!.IconTexture));
            var targeting = world.GetNode<AbilityTargetingController>("AbilityTargeting");
            hotbar.Activate(0, _ => Assert.Fail("Unexpected action"), request => targeting.Begin((EquipmentAbilityHotbarBinding)request.Binding));
            Assert.That(targeting.IsTargeting, Is.False);
            sync._PhysicsProcess(1d / 60);
            Assert.That(ship.ShipRuntime.Shield.Capacity, Is.EqualTo(100));
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(90 + regeneration).Within(.000001));
            var deadline = ship.ShipRuntime.AbilityCooldowns[0].Deadline;
            var receive = typeof(NetworkManager).GetMethod("QueueAbility", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var shipIndex = network.GetNetworkEntityIndex(ship.EntityId);
            receive.Invoke(network, new object[] { 1, sync.SessionWireIdentity, 1L, shipIndex,
                session.PlayerController.PlayerSession.ControlGeneration, shipIndex, "shieldRecharge", "shield_generator", (long)generator.Id.Value, (int)AbilitySourceKind.Equipment, false, 0f, 0f });
            sync._PhysicsProcess(1d / 60);
            Assert.That(ship.ShipRuntime.AbilityCooldowns[0].Deadline, Is.EqualTo(deadline));
            for (var step = 0; step < 6; step++) sync._PhysicsProcess(1d / 60);
            network.ActivateAbility("shieldRecharge", ship.EntityId, "shield_generator", (long)generator.Id.Value);
            sync._PhysicsProcess(1d / 60);
            Assert.That(ship.ShipRuntime.AbilityCooldowns[0].Deadline, Is.EqualTo(deadline));
            var allySpawn = network.GameWorld.ApproveSpawn(2, network.NetworkStartupData.PlayerStartupData);
            var ally = network.GameWorld.Entities[allySpawn.EntityId];
            var allyBaseShield = ally.ShipRuntime.Shield.Capacity;
            var allyIndex = network.GetNetworkEntityIndex(ally.EntityId);
            var generation = session.PlayerController.PlayerSession.ControlGeneration;
            var effects = world.GetNode<ShotPresentationController>("WeaponEffects");
            effects.Advance(sync.CompletedTick);
            ship.ShipPresentation.Shield._Process(2);
            ally.ShipPresentation.Shield._Process(2);
            var point = new Vector2(26, -3);
            var profile = GameplayDefinitions.Current.WeaponPresentations.GetById("laser_standard").Index;
            network.StageShot(new(sync.Session, sync.CompletedTick, 123, shipIndex, generation, 1, profile, 0,
                ship.GlobalPosition, ally.ToGlobal(point), Vector2.Right, true, true) { ShieldImpact = new(allyIndex, point) });
            ally.ShipPresentation.Present(new(200, 30), .9f);
            effects.Advance(sync.CompletedTick);
            Assert.That(ship.ShipPresentation.Shield.Visible, Is.False);
            Assert.That(ally.ShipPresentation.Shield.Visible, Is.True);
            Assert.That(ally.ShipPresentation.Shield.GetInstanceShaderParameter("hit_a").AsVector2(), Is.EqualTo(point));
            ally.ShipPresentation.Snap();
            foreach (var invalid in new[]
                     {
                         (Caster: 0, Target: shipIndex, Generation: generation, Session: sync.SessionWireIdentity),
                         (Caster: -1, Target: shipIndex, Generation: generation, Session: sync.SessionWireIdentity),
                         (Caster: int.MaxValue, Target: shipIndex, Generation: generation, Session: sync.SessionWireIdentity),
                         (Caster: shipIndex, Target: 0, Generation: generation, Session: sync.SessionWireIdentity),
                         (Caster: allyIndex, Target: shipIndex, Generation: generation, Session: sync.SessionWireIdentity),
                         (Caster: shipIndex, Target: shipIndex, Generation: generation + 1, Session: sync.SessionWireIdentity),
                         (Caster: shipIndex, Target: shipIndex, Generation: generation, Session: Guid.NewGuid().ToString("N"))
                     })
            {
                receive.Invoke(network, new object[] { 1, invalid.Session, 1000L, invalid.Caster,
                    invalid.Generation, invalid.Target, "shieldRecharge", "shield_generator", (long)generator.Id.Value, (int)AbilitySourceKind.Equipment, false, 0f, 0f });
                Assert.That(network.GameplaySimulation.AbilityCommandProcessor.Count, Is.Zero, "Invalid numeric references must be rejected before command admission.");
            }
            network.ActivateAbility("shieldRecharge", ally.EntityId, "shield_generator", (long)generator.Id.Value);
            sync._PhysicsProcess(1d / 60);
            Assert.That(ally.ShipRuntime.Shield.Capacity, Is.EqualTo(allyBaseShield));
            Assert.That(ally.ShipRuntime.ActiveBehaviours, Is.Empty);
            Assert.That(transfers.Transfer(new(edit, slot, generator.Id, ItemCellAddress.Inventory(generatorIndex), null,
                ship.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(TransferResult.Pending));
            sync._PhysicsProcess(1d / 60);
            Assert.That(targeting.IsTargeting, Is.False);
            Assert.That(hotbar.Resolve(0).Available, Is.False);
            Assert.That(ship.ShipRuntime.AbilityCooldowns, Is.Empty);
            Assert.That(ship.InventoryController.InventorySnapshot.Slots[generatorIndex]!.CooldownDeadlineTicks[0], Is.EqualTo(deadline));
            sync._PhysicsProcess(1d / 60);
            Assert.That(ship.InventoryController.InventorySnapshot.Slots[generatorIndex]!.CooldownDeadlineTicks[0], Is.EqualTo(deadline));
            Assert.That(ship.AbilitySet.Contains("shieldRecharge"), Is.False);
            Assert.That(ship.ShipRuntime.Shield.Capacity, Is.Zero);
            Assert.That(transfers.Transfer(new(edit, ItemCellAddress.Inventory(generatorIndex), generator.Id, slot, null,
                ship.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(TransferResult.Pending));
            sync._PhysicsProcess(1d / 60);
            Assert.That(ship.ShipRuntime.Shield.Capacity, Is.EqualTo(100));
            var source = AbilitySource.Equipment("shield_generator", (long)generator.Id.Value);
            Assert.That(ship.ShipRuntime.AbilityDeadline("shieldRecharge", source), Is.EqualTo(deadline));
            Assert.That(ship.RequestAbility(network.AbilityRuntime, "shieldRecharge", source, ship, ship.ShipRuntime.AuthoritativeTick),
                Is.EqualTo(AbilityActivationResult.OnCooldown));
            for (var i = 0; i < 301; i++) sync._PhysicsProcess(1d / 60);
            Assert.That(ship.ShipRuntime.Shield.Capacity, Is.EqualTo(100));
            Assert.That(ally.ShipRuntime.Shield.Capacity, Is.EqualTo(allyBaseShield));
            var removedSpawn = network.GameWorld.ApproveSpawn(3, network.NetworkStartupData.PlayerStartupData);
            var removedIndex = network.GetNetworkEntityIndex(removedSpawn.EntityId);
            network.GameWorld.Despawn(3);
            var feedback = new List<AbilityActivationResult>();
            network.AbilityFeedback += feedback.Add;
            network.ActivateAbility("shieldRecharge", removedSpawn.EntityId, "shield_generator", (long)generator.Id.Value);
            Assert.That(feedback, Is.EqualTo(new[] { AbilityActivationResult.Pending, AbilityActivationResult.TargetIsNotALivingAlly }),
                "A target removed before host admission must complete the pending ability.");
            Assert.That(network.GameplaySimulation.AbilityCommandProcessor.Count, Is.Zero);
            var requestField = typeof(NetworkManager).GetField("_nextRequest", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var rejectedRequest = (long)requestField.GetValue(network)!;
            receive.Invoke(network, new object[] { 1, sync.SessionWireIdentity, rejectedRequest, shipIndex,
                generation, removedIndex, "shieldRecharge", "shield_generator", (long)generator.Id.Value, (int)AbilitySourceKind.Equipment, false, 0f, 0f });
            Assert.That(feedback[^1], Is.EqualTo(AbilityActivationResult.TargetIsNotALivingAlly), "Duplicate requests retain their terminal result.");
            Assert.That(feedback.Count, Is.EqualTo(3));
            for (var step = 0; step < 6; step++) sync._PhysicsProcess(1d / 60);
            feedback.Clear();
            var unknownRequest = rejectedRequest + 1;
            requestField.SetValue(network, unknownRequest);
            receive.Invoke(network, new object[] { 1, sync.SessionWireIdentity, unknownRequest, shipIndex,
                generation, int.MaxValue, "shieldRecharge", "shield_generator", (long)generator.Id.Value, (int)AbilitySourceKind.Equipment, false, 0f, 0f });
            Assert.That(feedback, Is.EqualTo(new[] { AbilityActivationResult.TargetIsNotALivingAlly }),
                "An index removed from the host map must also receive terminal feedback.");
            Assert.That(network.GameplaySimulation.AbilityCommandProcessor.Count, Is.Zero);
            network.AbilityFeedback -= feedback.Add;
            Assert.That(errors, Is.Empty);
            canvas.UnbindInventory();
        }
        finally
        {
            coordinator.Stop();
            parent.Free();
        }
    }
}
