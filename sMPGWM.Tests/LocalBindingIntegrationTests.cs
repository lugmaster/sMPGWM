using Godot;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using GameConfigSystem = sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.UiSystem;
namespace sMPGWM.Tests;
[Category("Godot")]
public sealed class LocalBindingIntegrationTests
{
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

    [Test]
    public void ShipDeathDisablesAbilitiesAndDetachmentClearsPresentation()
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
                new(NetworkRole.Host, NetworkType.Lan, 10, 1000, Port: port) { AsteroidLayout = new AsteroidFieldLayout(0, 1, [], []) }, coordinator));
            session!.NetworkManager.CreateNetwork();
            Assert.That(errors, Is.Empty);
            session.PlayerController.SetSessionActive(true);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            var owner = session.PlayerController.PlayerSession!;
            var ship = owner.ControlledShip!;
            var originalInventory = ship.InventoryController.InventorySnapshot;
            var hotbar = (ItemHotbarController)typeof(UiCanvas).GetField("_hotbar", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas)!;
            var transfers = (InventoryEquipmentTransferService)typeof(UiCanvas).GetField("_transfers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas)!;
            var targeting = world.GetNode<AbilityTargetingController>("AbilityTargeting");
            var slot = ItemCellAddress.Equipment("shield_generator");
            var generator = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("shield_generator")]!;
            var edit = transfers.OpenEditSession();
            hotbar.SetEditSession(edit);
            Assert.That(hotbar.Assign(new(edit, hotbar.Revision, 0, slot, generator.Id, owner.InventoryController!.Revision, ship.EquipmentController.Revision)), Is.EqualTo(HotbarResult.Success));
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
            Assert.That(transfers.Transfer(new(edit, slot, generator.Id, ItemCellAddress.Inventory(0), null,
                ship.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(TransferResult.InvalidSession));
            var staleNotifications = 0;
            void OnHotbarChanged() => staleNotifications++;
            hotbar.Changed += OnHotbarChanged;
            Assert.That(ship.InventoryController.ItemStore.CreateItems(ship.InventoryController.ItemContainer, "lithium_ore", 1), Is.EqualTo(InventoryResult.Success));
            ship.ReleaseEquipment();
            Assert.That(staleNotifications, Is.Zero, "Detached containers must not notify the local hotbar.");
            hotbar.Changed -= OnHotbarChanged;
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
