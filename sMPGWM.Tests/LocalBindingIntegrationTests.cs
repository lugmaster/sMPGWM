using Godot;
using System.Reflection;
using System.Net;
using System.Net.Sockets;
using GameConfigSystem = sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InputSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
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
        var coordinator = new SessionCoordinator(() => { }, errors.Add, error => errors.Add(error.Message));
        GameSession? session = null;
        try
        {
            coordinator.Initialization.PrepareDefinitions(GameConfigSystem.GameConfig.EnsureCompatibilityData);
            coordinator.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                new(NetworkRole.Client, NetworkType.Lan, 10, 1000), coordinator));
            Assert.That(session!.Network.World.Items.IsEmpty, Is.True);
            Assert.That(session.Hotbar.IsBound, Is.False);
            session.Network.World.ApproveSpawn(1, new("fighter"));
            var ship = session.Player.Participant!.ControlledShip!;
            StartLoadout.Equip(ship, ship.Inventory);
            Assert.That(ship.Equipment.Snapshot.Slots[ship.Equipment.FindSlot("weapon_1")], Is.Not.Null);
            Assert.That(session.Network.ItemBaselineReady, Is.False);
            Assert.That(session.Hotbar.IsBound, Is.False);
            Assert.That(CanvasBinding(canvas, "_inventory"), Is.Null);
            Assert.That(CanvasBinding(canvas, "_equipment"), Is.Null);
            Assert.That(CanvasBinding(canvas, "_hotbar"), Is.Null);
            Assert.That(CanvasBinding(canvas, "_transfers"), Is.Null);
            var transfers = (InventoryEquipmentTransferService)typeof(sMPGWM.Scripts.PlayerControllerSystem.PlayerController)
                .GetField("_transfer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(session.Player)!;
            Assert.That(transfers.Ready, Is.False);
            Assert.That(transfers.OpenEditSession(), Is.Zero);
            session.Hotbar.SetEditSession(42);
            Assert.That(session.Hotbar.Clear(42, session.Hotbar.Revision, 0), Is.EqualTo(HotbarResult.InvalidSession));
            Assert.That(session.Hotbar.Activate(0, _ => Assert.Fail("Unbound action activated."),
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
    public void SessionShipSwitchCancelsTargetingRevokesEditsAndPreservesAssignments()
    {
        var parent = new Node();
        var world = new Node2D();
        var canvas = GD.Load<PackedScene>("res://scenes/game/ui_canvas.tscn").Instantiate<UiCanvas>();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        parent.AddChild(world);
        parent.AddChild(canvas);
        var errors = new List<string>();
        var coordinator = new SessionCoordinator(() => { }, errors.Add, e => errors.Add(e.Message));
        using var socket = new UdpClient(0);
        var port = ((IPEndPoint)socket.Client.LocalEndPoint!).Port;
        socket.Close();
        GameSession? session = null;
        try
        {
            coordinator.Initialization.PrepareDefinitions(GameConfigSystem.GameConfig.EnsureCompatibilityData);
            coordinator.Start(scope => session = GameSessionFactory.Create(scope, parent, canvas, world,
                new(NetworkRole.Host, NetworkType.Lan, 10, 1000, Port: port), coordinator));
            session!.Network.CreateNetwork();
            Assert.That(errors, Is.Empty);
            session.Player.SetSessionActive(true);
            typeof(InputController).GetProperty(nameof(InputController.IsWindowFocused))!.SetValue(null, true);
            var owner = session.Player.Participant!;
            var ship = owner.ControlledShip!;
            var originalInventory = ship.Inventory.Snapshot;
            var hotbar = (ItemHotbarController)typeof(UiCanvas).GetField("_hotbar", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas)!;
            var transfers = (InventoryEquipmentTransferService)typeof(UiCanvas).GetField("_transfers", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas)!;
            var targeting = world.GetNode<AbilityTargetingController>("AbilityTargeting");
            var slot = ItemCellAddress.Equipment("shield_generator");
            var generator = ship.Equipment.Snapshot.Slots[ship.Equipment.FindSlot("shield_generator")]!;
            var edit = transfers.OpenEditSession();
            hotbar.SetEditSession(edit);
            Assert.That(hotbar.Assign(new(edit, hotbar.Revision, 0, slot, generator.Id, owner.Inventory!.Revision, ship.Equipment.Revision)), Is.EqualTo(HotbarResult.NoChange));
            var binding = (EquipmentAbilityHotbarBinding)hotbar.Entries[0]!;
            targeting.Begin(binding);
            Assert.That(targeting.IsTargeting, Is.True);
            Assert.That(session.Player.InputPolicy.IsContextAvailable(InputContext.AbilityTargeting), Is.True);
            Assert.That(session.Player.InputPolicy.IsContextAvailable(InputContext.Flight), Is.True);
            Assert.That(session.Player.InputPolicy.CanUseFlightPointerActions(false), Is.False);
            var spawned = session.Network.World.ApproveSpawn(2, new("fighter"));
            var replacement = session.Network.World.Entities[spawned.EntityId];
            Assert.That(replacement.Equipment.Revision, Is.EqualTo(ship.Equipment.Revision));
            var replacementInventory = replacement.Inventory.Snapshot;
            owner.AssignShip(replacement);
            Assert.That(targeting.IsTargeting, Is.False);
            Assert.That(ship.Inventory.Snapshot, Is.SameAs(originalInventory));
            Assert.That(replacement.Inventory.Snapshot, Is.SameAs(replacementInventory));
            Assert.That(CanvasBinding(canvas, "_inventory"), Is.SameAs(replacement.Inventory));
            Assert.That(hotbar.IsBound, Is.True);
            Assert.That(session.Player.InputPolicy.IsContextAvailable(InputContext.AbilityTargeting), Is.False);
            Assert.That(session.Player.InputPolicy.CanUseFlightPointerActions(false), Is.True);
            Assert.That(hotbar.Entries[0], Is.EqualTo(binding));
            Assert.That(hotbar.Resolve(0).Available, Is.True);
            Assert.That(typeof(UiCanvas).GetField("_hotbar", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas), Is.SameAs(hotbar));
            Assert.That(typeof(UiCanvas).GetField("_equipment", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas), Is.SameAs(replacement.Equipment));
            var current = replacement.Equipment.Snapshot.Slots[replacement.Equipment.FindSlot("shield_generator")]!;
            Assert.That(transfers.Transfer(new(edit, slot, current.Id, ItemCellAddress.Inventory(0), null, owner.Inventory!.Revision, replacement.Equipment.Revision)), Is.EqualTo(TransferResult.InvalidSession));
            targeting.Begin(binding);
            Assert.That(targeting.IsTargeting, Is.True);
            var staleNotifications = 0;
            void OnHotbarChanged() => staleNotifications++;
            hotbar.Changed += OnHotbarChanged;
            Assert.That(ship.Inventory.Items.CreateItems(ship.Inventory.Container, "mock_standard_resource", 1), Is.EqualTo(InventoryResult.Success));
            ship.ReleaseEquipment();
            Assert.That(staleNotifications, Is.Zero, "Previous containers must not notify the local hotbar after switching ships.");
            hotbar.Changed -= OnHotbarChanged;
            Assert.That(targeting.IsTargeting, Is.True, "Previous ship equipment no longer owns targeting subscriptions.");
            owner.AssignShip(null);
            owner.AssignShip(null);
            Assert.That(targeting.IsTargeting, Is.False);
            Assert.That(hotbar.IsBound, Is.False);
            Assert.That(CanvasBinding(canvas, "_hotbar"), Is.Null);
            Assert.That(CanvasBinding(canvas, "_equipment"), Is.Null);
            Assert.That(transfers.Ready, Is.False);
            Assert.That(transfers.OpenEditSession(), Is.Zero);
            Assert.That(hotbar.Entries[0], Is.EqualTo(binding));
            Assert.That(hotbar.Resolve(0).Available, Is.False);
            Assert.That(typeof(UiCanvas).GetField("_inventory", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(canvas), Is.SameAs(owner.Inventory));
            owner.AssignShip(replacement);
            Assert.That(hotbar.Resolve(0).Available, Is.True);
            Assert.That(hotbar.IsBound, Is.True);
            Assert.That(replacement.Inventory.Snapshot, Is.SameAs(replacementInventory));
            var equipmentBeforeDeath = replacement.Equipment.Snapshot;
            Assert.That(replacement.Runtime.SetHealthCurrent(0), Is.True);
            Assert.That(replacement.Runtime.IsAlive, Is.False);
            Assert.That(owner.ControlledShip, Is.SameAs(replacement));
            Assert.That(owner.Inventory, Is.SameAs(replacement.Inventory));
            Assert.That(replacement.Inventory.Snapshot, Is.SameAs(replacementInventory));
            Assert.That(replacement.Equipment.Snapshot, Is.SameAs(equipmentBeforeDeath));
            Assert.That(CanvasBinding(canvas, "_inventory"), Is.SameAs(replacement.Inventory));
            Assert.That(CanvasBinding(canvas, "_equipment"), Is.SameAs(replacement.Equipment));
            Assert.That(CanvasBinding(canvas, "_hotbar"), Is.SameAs(hotbar));
            Assert.That(hotbar.IsBound, Is.True);
            Assert.That(hotbar.Resolve(0).Available, Is.False);
            Assert.That(hotbar.Activate(0, _ => Assert.Fail("Dead ship action activated."), _ => Assert.Fail("Dead ship ability activated.")), Is.EqualTo(HotbarResult.Unavailable));
            Assert.That(errors, Is.Empty);
            coordinator.Stop();
            coordinator.Stop();
            Assert.That(session.Hotbar.IsBound, Is.False);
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
