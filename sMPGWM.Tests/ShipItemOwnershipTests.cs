using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.NetworkSystem;
using sMPGWM.Scripts.AbilitySystem;
using Godot;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.WorldSystem;
using GameWorld = sMPGWM.Scripts.WorldSystem.GameWorld;
namespace sMPGWM.Tests;
[Category("Godot")]
public sealed class ShipItemOwnershipTests
{
    [Test]
    public void InvalidCombinedLoadoutLeavesBothContainersAndGameplayUnchanged()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var player = world.Players[1];
            var ship = player.ControlledShip!;
            var definition = (EngineItemDefinition)GameplayDefinitions.Current.Items.GetById("ion_thruster") with
                { Mass = float.MaxValue };
            var item = new ItemEntity(ItemEntityId.Create(), definition, 1);
            var slots = new ItemEntity?[player.ControlledShip!.InventoryController.Capacity];
            slots[0] = item;
            Assert.That(world.ItemStore.Confirm(new[] { new ItemContainerConfirmation(player.ControlledShip!.InventoryController.ItemContainer, slots, 1) }), Is.True);
            var inventory = player.ControlledShip!.InventoryController.InventorySnapshot;
            var equipment = ship.EquipmentController.EquipmentSnapshot;
            var stats = ship.ResolvedShipStats;
            var resources = ship.ShipRuntime.Shield;
            var revision = ship.ShipRuntime.Revision;
            var request = new TransferRequest(0, ItemCellAddress.Inventory(0), item.Id, ItemCellAddress.Equipment("engine"), null,
                player.ControlledShip!.InventoryController.Revision, ship.EquipmentController.Revision);
            Assert.That(player.Transfer(request), Is.EqualTo(TransferResult.IncompatiblePlacement));
            Assert.That(player.ControlledShip!.InventoryController.InventorySnapshot, Is.SameAs(inventory));
            Assert.That(ship.EquipmentController.EquipmentSnapshot, Is.SameAs(equipment));
            Assert.That(ship.ResolvedShipStats, Is.EqualTo(stats));
            Assert.That(ship.ShipRuntime.Shield, Is.EqualTo(resources));
            Assert.That(ship.ShipRuntime.Revision, Is.EqualTo(revision));
            Assert.That(world.ItemStore.GetLocation(item.Id).ContainerId, Is.EqualTo(player.ControlledShip!.InventoryController.ItemContainer.Id));
        }
        finally { world.Free(); }
    }
    [Test]
    public void ConfirmationRejectsRetainedDuplicatesAndEqualRevisionConflictsAtomically()
    {
        var store = new ItemStore();
        using var first = new InventoryController(store);
        using var retained = new InventoryController(store);
        store.CreateItems(first.ItemContainer, "ion_thruster", 1);
        store.CreateItems(retained.ItemContainer, "ion_thruster", 1);
        var before = first.InventorySnapshot;
        var conflicting = new ItemEntity?[first.Capacity];
        Assert.That(store.Confirm(new[] { new ItemContainerConfirmation(first.ItemContainer, conflicting, first.Revision) }), Is.False);
        conflicting[0] = retained.InventorySnapshot.Slots[0];
        Assert.That(store.Confirm(new[] { new ItemContainerConfirmation(first.ItemContainer, conflicting, first.Revision + 1) }), Is.False);
        Assert.That(first.InventorySnapshot, Is.SameAs(before));
        Assert.That(store.GetLocation(retained.InventorySnapshot.Slots[0]!.Id).ContainerId, Is.EqualTo(retained.ItemContainer.Id));
        var candidate = new ItemEntity?[first.Capacity];
        candidate[0] = before.Slots[0];
        Assert.That(store.Confirm(new[] { new ItemContainerConfirmation(first.ItemContainer, candidate, first.Revision) }), Is.True);
    }
    [Test]
    public void FailedSpawnDestroysPrivateInventoryAndEquipmentBeforeRestart()
    {
        var store = new ItemStore();
        using var initial = new InventoryController(store);
        store.CreateItems(initial.ItemContainer, "ion_thruster", 1);
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        ShipController? failedShip = null;
        ItemEntityId failedItem = default;
        void Reject(ShipController ship)
        {
            failedShip = ship;
            failedItem = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("engine")]!.Id;
            throw new InvalidOperationException("Reject completed composition.");
        }
        world.EntitySpawned += Reject;
        try
        {
            Assert.Throws<InvalidOperationException>(() => world.ApproveSpawn(1, new("fighter")));
            Assert.That(world.Players, Is.Empty);
            Assert.That(world.Entities, Is.Empty);
            Assert.That(GodotObject.IsInstanceValid(failedShip), Is.False);
            Assert.Throws<KeyNotFoundException>(() => world.ItemStore.GetItem(failedItem));
            world.EntitySpawned -= Reject;
            world.ApproveSpawn(1, new("fighter"));
            Assert.That(world.Players[1].ControlledShip!.ShipRuntime.Shield.Current, Is.GreaterThan(0));
            Assert.That(world.Players[1].ControlledShip!.InventoryController.ItemStore, Is.SameAs(world.ItemStore));
        }
        finally { world.Free(); }
    }

    [TestCase(5, false)]
    [TestCase(5, true)]
    [TestCase(10, false)]
    [TestCase(10, true)]
    public void TransferCostAtSessionScale(int players, bool shared)
    {
        var common = new ItemStore();
        var inventories = new InventoryController[players];
        var equipment = new EquipmentController[players];
        try
        {
            for (var i = 0; i < players; i++)
            {
                var store = shared ? common : new ItemStore();
                inventories[i] = new(store);
                equipment[i] = new(store);
                Assert.That(store.CreateItems(inventories[i].ItemContainer, "ion_thruster", 128), Is.EqualTo(InventoryResult.Success));
            }
            var inventory = inventories[0];
            var installed = equipment[0];
            var engine = installed.FindSlot("engine");
            var id = inventory.InventorySnapshot.Slots[0]!.Id;
            var from = new ItemLocation(inventory.ItemContainer.Id, 0);
            var to = new ItemLocation(installed.ItemContainer.Id, engine);
            var allocated = GC.GetAllocatedBytesForCurrentThread();
            var gen0 = GC.CollectionCount(0);
            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            for (var i = 0; i < 200; i++)
            {
                if (inventory.ItemStore.TransferItem(id, from, to, inventory.Revision, installed.Revision) != TransferResult.Success ||
                    inventory.ItemStore.TransferItem(id, to, from, installed.Revision, inventory.Revision) != TransferResult.Success)
                    Assert.Fail("Transfer benchmark command failed.");
            }
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            var collections = GC.CollectionCount(0) - gen0;
            TestContext.Out.WriteLine($"Transfer cost: players={players} shared={shared} transfers=400 ms={elapsed:F3} bytes={bytes} gen0={collections}");
            Assert.That(inventory.ItemStore.GetLocation(id), Is.EqualTo(from));
        }
        finally
        {
            for (var i = 0; i < players; i++) { equipment[i]?.Dispose(); inventories[i]?.Dispose(); }
        }
    }
    [Test]
    public void PrivateBaselinesRejectConflictingScopesAndOldControlAndSupportNoShip()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        host.ItemStore.CreateItems(host.InventoryController.ItemContainer, "ion_thruster", 1);
        var baseline = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(baseline, client.PlayerSession), Is.True);
        var snapshot = client.InventoryController.InventorySnapshot;
        var wrongInventory = baseline.Duplicate(true);
        wrongInventory[3] = baseline[3].AsInt64() + 100000;
        Assert.That(ItemSnapshotCodec.Apply(wrongInventory, client.PlayerSession), Is.False);
        var wrongEquipment = baseline.Duplicate(true);
        wrongEquipment[4] = baseline[4].AsInt64() + 100000;
        Assert.That(ItemSnapshotCodec.Apply(wrongEquipment, client.PlayerSession), Is.False);
        Assert.That(client.InventoryController.InventorySnapshot, Is.SameAs(snapshot));
        client.PlayerSession.ControlledShip!.EvictEquipmentReplica();
        host.PlayerSession.AssignShip(null);
        client.PlayerSession.AssignShip(null);
        Assert.That(ItemSnapshotCodec.IsOldBinding(baseline, client.PlayerSession), Is.True);
        Assert.That(ItemSnapshotCodec.Apply(baseline, client.PlayerSession), Is.False);
        var noShip = ItemSnapshotCodec.Encode(host.PlayerSession);
        Assert.That(ItemSnapshotCodec.Apply(noShip, client.PlayerSession), Is.True);
        Assert.That(host.PlayerSession.InventoryController, Is.Null);
        Assert.That(client.PlayerSession.InventoryController, Is.Null);
        Assert.That(client.PlayerSession.ControlledShip, Is.Null);
        Assert.That(client.PlayerSession.Transfer(new(0, ItemCellAddress.Inventory(0), default,
            ItemCellAddress.Inventory(1), null, 0, 0)), Is.EqualTo(TransferResult.InvalidSession));
    }
    [Test]
    public void ReplacementOverflowWithLiveEffectPreservesItemsGrantsStatsAndResources()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        using var abilities = new sMPGWM.Scripts.AbilitySystem.AbilityRuntime(GameplayTestData.Load());
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            var player = world.Players[1];
            var ship = player.ControlledShip!;
            world.ItemStore.CreateItems(player.ControlledShip!.InventoryController.ItemContainer, "electromagnetic_deflector", 1);
            var original = player.ControlledShip!.InventoryController.InventorySnapshot.Slots[0]!;
            var address = ItemCellAddress.Equipment("shield_generator");
            Assert.That(player.Transfer(new(0, ItemCellAddress.Inventory(0), original.Id, address, null,
                player.ControlledShip!.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
            ship.ShipRuntime.SetShieldCurrent(20);
            Assert.That(ship.ShipRuntime.ApplyBehaviour(new SupportedBehaviour(abilities.GameplayCatalogues.Behaviours.GetById("shieldCapacityBoost"), 1800, 0, .5), 1, 1, out _),
                Is.True);
            var definition = (ShieldGeneratorItemDefinition)GameplayDefinitions.Current.Items.GetById("electromagnetic_deflector") with
                { ShieldCapacity = double.MaxValue / 1.2, RechargeTime = 5000, DownTime = 3000, AbilityIds = new[] { "shieldCapacityBoost" } };
            var candidate = new ItemEntity(ItemEntityId.Create(), definition, 1);
            var slots = new ItemEntity?[player.ControlledShip!.InventoryController.Capacity];
            slots[0] = candidate;
            Assert.That(world.ItemStore.Confirm(new[] { new ItemContainerConfirmation(player.ControlledShip!.InventoryController.ItemContainer, slots, player.ControlledShip!.InventoryController.Revision + 1) }), Is.True);
            var inventory = player.ControlledShip!.InventoryController.InventorySnapshot;
            var equipment = ship.EquipmentController.EquipmentSnapshot;
            var stats = ship.ResolvedShipStats;
            var shield = ship.ShipRuntime.Shield;
            var energy = ship.ShipRuntime.Energy;
            var behaviour = ship.ShipRuntime.ActiveBehaviours[0];
            var revision = ship.ShipRuntime.Revision;
            var notifications = 0;
            ship.ShipRuntime.Changed += () => notifications++;
            Assert.That(player.Transfer(new(0, ItemCellAddress.Inventory(0), candidate.Id, address, original.Id,
                player.ControlledShip!.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(TransferResult.IncompatiblePlacement));
            Assert.That(player.ControlledShip!.InventoryController.InventorySnapshot, Is.SameAs(inventory));
            Assert.That(ship.EquipmentController.EquipmentSnapshot, Is.SameAs(equipment));
            Assert.That(ship.ResolvedShipStats, Is.EqualTo(stats));
            Assert.That(ship.ShipRuntime.Shield, Is.EqualTo(shield));
            Assert.That(ship.ShipRuntime.Energy, Is.EqualTo(energy));
            Assert.That(ship.ShipRuntime.ActiveBehaviours[0], Is.EqualTo(behaviour));
            Assert.That(ship.ShipRuntime.Revision, Is.EqualTo(revision));
            Assert.That(ship.ProvidesEquipmentAbility("shield_generator", (long)original.Id.Value, "shieldCapacityBoost"), Is.True);
            Assert.That(ship.ProvidesEquipmentAbility("shield_generator", (long)candidate.Id.Value, "shieldCapacityBoost"), Is.False);
            Assert.That(notifications, Is.Zero);
        }
        finally { world.Free(); }
    }
    [Test]
    public void EvictingPrivateEquipmentPreservesConfirmedPublicShipState()
    {
        using var host = new ShipItemTestContext();
        using var client = new ShipItemTestContext();
        host.ItemStore.CreateItems(host.InventoryController.ItemContainer, "electromagnetic_deflector", 1);
        var generator = host.InventoryController.InventorySnapshot.Slots[0]!;
        Assert.That(host.Transfer(new(0, ItemCellAddress.Inventory(0), generator.Id, ItemCellAddress.Equipment("shield_generator"), null,
            host.InventoryController.Revision, host.EquipmentController.Revision)), Is.EqualTo(TransferResult.Success));
        Assert.That(ItemSnapshotCodec.Apply(ItemSnapshotCodec.Encode(host.PlayerSession), client.PlayerSession), Is.True);
        var ship = client.PlayerSession.ControlledShip!;
        ship.ShipRuntime.ApplyTestStats(new(0, 0, 0, 0, 0, 0, 0, 100, 5000, 3000, 0, 0, 0) { HealthCapacity = ship.Definition.Health }, 0);
        ship.ShipRuntime.SetShieldCurrent(37);
        var stats = ship.ResolvedShipStats;
        var shield = ship.ShipRuntime.Shield;
        var revision = ship.ShipRuntime.Revision;
        ship.EvictEquipmentReplica();
        Assert.That(ship.EquipmentController.Revision, Is.Zero);
        Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("shield_generator")], Is.Null);
        Assert.That(ship.ShipRuntime.AbilityGrants.ContainsSource("item:" + generator.Id, "shieldCapacityBoost"), Is.False);
        Assert.Throws<KeyNotFoundException>(() => client.ItemStore.GetItem(generator.Id));
        Assert.That(ship.ResolvedShipStats, Is.EqualTo(stats));
        Assert.That(ship.ShipRuntime.Shield, Is.EqualTo(shield));
        Assert.That(ship.ShipRuntime.Revision, Is.EqualTo(revision));
        Assert.That(ItemSnapshotCodec.Apply(ItemSnapshotCodec.Encode(host.PlayerSession), client.PlayerSession), Is.True);
        Assert.That(ship.ProvidesEquipmentAbility("shield_generator", (long)generator.Id.Value, "shieldCapacityBoost"), Is.True);
        Assert.That(ship.ShipRuntime.Shield, Is.EqualTo(shield));
    }
}
