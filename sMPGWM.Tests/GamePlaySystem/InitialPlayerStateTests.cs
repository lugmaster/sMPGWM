using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.InventorySystem;
using sMPGWM.Scripts.ItemSystem.Hotbar;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.GamePlaySystem;

[Category("Godot")]
public sealed class InitialPlayerStateTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void HostPresetAppliesOnceToEachJoiningPlayer(bool development)
    {
        var world = new GameWorld { AuthoritativeItems = true,
            Loadout = development ? new DevelopmentLoadout() : new StartLoadout() };
        try
        {
            for (var peer = 1; peer <= 3; peer++)
            {
                world.ApproveSpawn(peer, PlayerStartupData.Create());
                var owner = world.Players[peer];
                var snapshot = owner.InventoryController!.InventorySnapshot;
                if (development) AssertDevelopmentInventory(snapshot);
                else Assert.That(snapshot.Occupied, Is.Empty);
                var ship = owner.ControlledShip!;
                var equipment = ship.EquipmentController.EquipmentSnapshot;
                Assert.That(equipment.Slots[ship.EquipmentController.FindSlot("radar_scanner")]?.DefinitionId,
                    Is.EqualTo(development ? "basic_radar_scanner" : null));
                Assert.That(equipment.Slots[ship.EquipmentController.FindSlot("tool_fixture")]!.DefinitionId,
                    Is.EqualTo(development ? "advanced_tool_fixture" : "basic_tool_fixture"));
                Assert.That(equipment.MaxWeaponSlots, Is.EqualTo(2));
                Assert.That(equipment.UsedWeaponSlots, Is.EqualTo(development ? 2 : 1));
                Assert.That(equipment.FreeWeaponSlots, Is.EqualTo(development ? 0 : 1));
                Assert.That(equipment.Slots[ship.EquipmentController.FindSlot("weapon_1")]!.DefinitionId, Is.EqualTo(development ? "vulcan_mk2" : "vulcan_mk1"));
                Assert.That(equipment.Slots[ship.EquipmentController.FindSlot("weapon_2")]?.DefinitionId,
                    Is.EqualTo(development ? "hercules_mk1" : null));
                Assert.That(equipment.Slots[ship.EquipmentController.FindSlot("hightech_slot_1")]?.DefinitionId,
                    Is.EqualTo(development ? "heavy_weapon_upgrade" : null));
                ship.ShipRuntime.SetShieldCurrent(37);
                world.ApproveSpawn(peer, PlayerStartupData.Create());
                Assert.That(owner.InventoryController!.InventorySnapshot, Is.SameAs(snapshot));
                Assert.That(ship.EquipmentController.EquipmentSnapshot, Is.SameAs(equipment));
                var spare = world.SpawnEntity(new EntitySpawnRecord(Guid.NewGuid().ToString("N"), "fighter", default, 0, default));
                Assert.That(owner.InventoryController, Is.SameAs(ship.InventoryController));
                Assert.That(ship.InventoryController!.InventorySnapshot, Is.SameAs(snapshot));
                foreach (var item in spare.EquipmentController.EquipmentSnapshot.Slots) Assert.That(item, Is.Null);
                Assert.That(ship.EquipmentController.EquipmentSnapshot, Is.SameAs(equipment));
                Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(37));
            }
        }
        finally { world.Clear(); world.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void RestorationPreservesLoadoutWhenPresetChanges(bool development)
    {
        var source = new GameWorld { AuthoritativeItems = true,
            Loadout = development ? new DevelopmentLoadout() : new StartLoadout() };
        var restored = new GameWorld { AuthoritativeItems = true,
            Loadout = development ? new StartLoadout() : new DevelopmentLoadout() };
        try
        {
            var host = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
            host.AddChild(source);
            host.AddChild(restored);
            source.ApproveSpawn(1, PlayerStartupData.Create());
            source.Players[1].ControlledShip!.ShipRuntime.SetShieldCurrent(37);
            var saved = source.CaptureState(0, 0);
            restored.RestoreState(saved);
            restored.ApproveSpawn(1, PlayerStartupData.Create());
            var owner = restored.Players[1];
            Assert.That(owner.InventoryController!.InventorySnapshot.Slots, Is.EqualTo(saved.Ships[0].Inventory!.Slots));
            Assert.That(owner.ControlledShip!.EquipmentController.EquipmentSnapshot.Slots, Is.EqualTo(saved.Ships[0].Equipment!.Slots));
            Assert.That(owner.ControlledShip.ShipRuntime.Shield.Current, Is.EqualTo(37));
        }
        finally { source.Clear(); source.Free(); restored.Clear(); restored.Free(); }
    }

    private static void AssertDevelopmentInventory(InventorySnapshot snapshot)
    {
        var data = GameplayDefinitions.Current;
        var inventoryId = data.Loadouts.GetById("development").StartingInventoryId;
        var expected = new Dictionary<string, long>(StringComparer.Ordinal);
        var expectedStacks = 0L;
        foreach (var entry in data.StartingInventories.GetById(inventoryId).Items)
        {
            expected.Add(entry.ItemId, entry.Quantity);
            var limit = data.Items.GetById(entry.ItemId).StackLimit;
            expectedStacks += (entry.Quantity + limit - 1) / limit;
        }
        var actual = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var item in snapshot.Slots)
        {
            if (item == null) continue;
            Assert.That(item.Count, Is.InRange(1, item.ItemDefinition.StackLimit), item.DefinitionId);
            actual.TryGetValue(item.DefinitionId, out var quantity);
            actual[item.DefinitionId] = quantity + item.Count;
        }
        Assert.That(actual, Is.EquivalentTo(expected));
        Assert.That(snapshot.Occupied.Count, Is.EqualTo(expectedStacks));
    }

    [Test]
    public void ProductionStartupCanMoveAndManuallySelectEquippedAbility()
    {
        new StartLoadout().ValidateDefinitions(GameplayDefinitions.Current.Items);
        using var initial = new InventoryController();
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
            var record = world.ApproveSpawn(1, PlayerStartupData.Create());
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            Assert.That(ship.ShipRuntime.MovementAvailable, Is.True);
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(ship.ShipRuntime.Shield.Capacity));
            Assert.That(ship.ShipRuntime.Energy.Current, Is.Zero);
            Assert.That(owner.InventoryController!.InventorySnapshot.Occupied, Is.Empty);
            Assert.That(ship.EquipmentController.EquipmentSnapshot.MaxWeaponSlots, Is.EqualTo(2));
            Assert.That(ship.EquipmentController.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(1));
            Assert.That(ship.EquipmentController.EquipmentSnapshot.FreeWeaponSlots, Is.EqualTo(1));
            Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("tool_fixture")]!.DefinitionId, Is.EqualTo("basic_tool_fixture"));
            Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_1")]!.ItemDefinition.CategoryId, Is.EqualTo("light_weapon"));
            for (var weapon = 2; weapon <= 2; weapon++)
                Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_" + weapon)], Is.Null);
            for (var index = 0; index < ship.EquipmentController.Definitions.Count; index++)
                if (ship.EquipmentController.Definitions[index].AcceptedCategory is "radar_scanner" or "hightech_slot" or "mining_lasers" or "repairing_lasers")
                    Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[index], Is.Null);
                else if (!ship.EquipmentController.Definitions[index].IsWeaponSlot)
                    Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[index], Is.Not.Null);
            using var transfers = new InventoryEquipmentTransferService(owner.InventoryController, ship.EquipmentController);
            using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
            using var hotbar = new ItemHotbarController(owner.InventoryController, ship.EquipmentController, transfers)
            { SupportsAbility = id => abilities.GameplayCatalogues.AbilityDefinitions.IsSupported(id, out _) };
            Assert.That(hotbar.CaptureAbilitySelection(), Is.Empty);
            Assert.That(ship.AbilitySelection.Entries, Is.Empty);
            var session = transfers.OpenEditSession();
            hotbar.SetEditSession(session);
            var sourceItem = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("shield_generator")]!;
            Assert.That(hotbar.Assign(new(session, hotbar.Revision, 0,
                ItemCellAddress.Equipment("shield_generator"), sourceItem.Id,
                owner.InventoryController.Revision, ship.EquipmentController.Revision)), Is.EqualTo(HotbarResult.Success));
            ship.AbilitySelection.Replace(hotbar.CaptureAbilitySelection());
            Assert.That(hotbar.Entries[0], Is.TypeOf<EquipmentAbilityHotbarBinding>());
            Assert.That(hotbar.Resolve(0).Available, Is.True);
            for (var tick = 1; tick <= 60; tick++) ship.ShipRuntime.AdvanceResources(tick);
            ship.ShipRuntime.SetShieldCurrent(10);
            var activated = false;
            Assert.That(hotbar.Activate(0, _ => Assert.Fail("Unexpected action binding."), request =>
            {
                var binding = (EquipmentAbilityHotbarBinding)request.Binding;
                Assert.That(ship.RequestAbility(abilities, binding.AbilityId,
                    AbilitySource.Equipment(binding.SlotKey, checked((long)sourceItem.Id.Value)), ship, 61),
                    Is.EqualTo(AbilityActivationResult.Accepted));
                activated = true;
            }), Is.EqualTo(HotbarResult.Success));
            Assert.That(activated, Is.True);
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(60));
            ship.SetInput(new ShipInputState(Vector2.Right, 0, false, false, false, true));
            ship.Simulate(1d / 60);
            Assert.That(ship.Velocity.Length(), Is.GreaterThan(0));
            Assert.That(world.ApproveSpawn(1, PlayerStartupData.Create()), Is.EqualTo(record));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void RepeatedInitializationPreservesItemsResourcesAndUserHotbar()
    {
        using var initial = new InventoryController();
        var world = new GameWorld { AuthoritativeItems = true, Loadout = new StartLoadout() };
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var owner = world.Players[1];
            var ship = owner.ControlledShip!;
            var equipment = ship.EquipmentController.EquipmentSnapshot;
            var inventory = owner.InventoryController!.InventorySnapshot;
            ship.ShipRuntime.SetShieldCurrent(37);
            using var transfers = new InventoryEquipmentTransferService(owner.InventoryController, ship.EquipmentController);
            using var hotbar = new ItemHotbarController(owner.InventoryController, ship.EquipmentController, transfers);
            hotbar.InitializeEquipmentAbilities();
            hotbar.SetEditSession(123);
            Assert.That(hotbar.Clear(123, hotbar.Revision, 0), Is.EqualTo(HotbarResult.Success));
            var hotbarRevision = hotbar.Revision;
            world.ApproveSpawn(1, PlayerStartupData.Create());
            new StartLoadout().Equip(ship, owner.InventoryController);
            ship.ShipRuntime.InitializeResources();
            hotbar.InitializeEquipmentAbilities();
            Assert.That(ship.ShipRuntime.Shield.Current, Is.EqualTo(37));
            Assert.That(ship.EquipmentController.EquipmentSnapshot, Is.SameAs(equipment));
            Assert.That(owner.InventoryController!.InventorySnapshot, Is.SameAs(inventory));
            Assert.That(hotbar.Entries[0], Is.Null);
            Assert.That(hotbar.Revision, Is.EqualTo(hotbarRevision));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void ExplicitEmptyWorldDoesNotGainStarterEquipment()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.ApproveSpawn(1, PlayerStartupData.Create());
            var owner = world.Players[1];
            Assert.That(owner.InventoryController!.InventorySnapshot.Occupied, Is.Empty);
            foreach (var item in owner.ControlledShip!.EquipmentController.EquipmentSnapshot.Slots) Assert.That(item, Is.Null);
            Assert.That(owner.ControlledShip.ShipRuntime.MovementAvailable, Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }
}
