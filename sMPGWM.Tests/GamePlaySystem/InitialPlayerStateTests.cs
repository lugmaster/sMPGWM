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
                Assert.That(equipment.Slots[ship.EquipmentController.FindSlot("weapon_fixture")]!.DefinitionId,
                    Is.EqualTo(development ? "advanced_weapon_fixture" : "basic_weapon_fixture"));
                Assert.That(equipment.MaxWeaponSlots, Is.EqualTo(development ? 9 : 3));
                Assert.That(equipment.UsedWeaponSlots, Is.EqualTo(development ? 5 : 1));
                Assert.That(equipment.FreeWeaponSlots, Is.EqualTo(development ? 4 : 2));
                Assert.That(equipment.Slots[ship.EquipmentController.FindSlot("weapon_1")]!.DefinitionId, Is.EqualTo("vulcan_mk1"));
                Assert.That(equipment.Slots[ship.EquipmentController.FindSlot("weapon_2")]?.DefinitionId,
                    Is.EqualTo(development ? "laser_mk1" : null));
                Assert.That(equipment.Slots[ship.EquipmentController.FindSlot("weapon_3")]?.DefinitionId,
                    Is.EqualTo(development ? "mock_standard_heavy_weapon" : null));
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
            restored.ApproveSpawn(1, new("fighter"));
            var owner = restored.Players[1];
            Assert.That(owner.InventoryController!.InventorySnapshot.Slots, Is.EqualTo(saved.Ships[0].Inventory!.Slots));
            Assert.That(owner.ControlledShip!.EquipmentController.EquipmentSnapshot.Slots, Is.EqualTo(saved.Ships[0].Equipment.Slots));
            Assert.That(owner.ControlledShip.ShipRuntime.Shield.Current, Is.EqualTo(37));
        }
        finally { source.Clear(); source.Free(); restored.Clear(); restored.Free(); }
    }

    private static void AssertDevelopmentInventory(InventorySnapshot snapshot)
    {
        Assert.That(snapshot.Occupied.Count, Is.EqualTo(129));
        AssertStacks(snapshot, "ion_thruster", 1, 1);
        AssertStacks(snapshot, "impuls_thruster", 1);
        AssertStacks(snapshot, "iron_hull", 1, 1);
        AssertStacks(snapshot, "steel_hull", 1);
        AssertStacks(snapshot, "electromagnetic_deflector", 1, 1);
        AssertStacks(snapshot, "plasma_field_deflector", 1);
        AssertStacks(snapshot, "neutron_reactor", 1, 1);
        AssertStacks(snapshot, "fusion_reactor", 1);
        AssertStacks(snapshot, "basic_radar_scanner", 1);
        AssertStacks(snapshot, "advanced_radar_scanner", 1, 1);
        AssertStacks(snapshot, "basic_weapon_fixture", 1, 1);
        AssertStacks(snapshot, "basic_tool_fixture", 1);
        AssertStacks(snapshot, "advanced_tool_fixture", 1);
        AssertStacks(snapshot, "mining_laser_mk1", 1);
        AssertStacks(snapshot, "repairing_laser_mk1", 1);
        AssertStacks(snapshot, "advanced_weapon_fixture");
        AssertStacks(snapshot, "vulcan_mk1", 1);
        AssertStacks(snapshot, "laser_mk1", 1);
        AssertStacks(snapshot, "mock_standard_medium_weapon", 1, 1);
        AssertStacks(snapshot, "mock_advanced_medium_weapon", 1, 1);
        AssertStacks(snapshot, "mock_standard_heavy_weapon", 1);
        AssertStacks(snapshot, "mock_advanced_heavy_weapon", 1, 1);
        AssertStacks(snapshot, "mock_standard_consumable", 10, 10, 7);
        AssertStacks(snapshot, "mock_advanced_consumable", 1000, 250);
        AssertStacks(snapshot, "heal-mock-item", 20);
        AssertStacks(snapshot, "disrupted-mock-item", 20);
        AssertStacks(snapshot, "revive-mock-item", 20);
        AssertStacks(snapshot, "onDeathFailSafe-mock-item", 20);
        AssertStacks(snapshot, "energyProductionSurge-mock-item", 20);
        AssertStacks(snapshot, "lithium_ore", 27);
        var ironStacks = new int[50];
        Array.Fill(ironStacks, 25);
        AssertStacks(snapshot, "iron_ore", ironStacks);
        AssertStacks(snapshot, "graphite_raw", 25);
        AssertStacks(snapshot, "titanium_ore", 25);
        AssertStacks(snapshot, "organic_regolith", 25);
        AssertStacks(snapshot, "uranium_ore", 25);
        AssertStacks(snapshot, "amber_gold_crystal", 25);
        AssertStacks(snapshot, "pitch_violet_crystal", 25);
        AssertStacks(snapshot, "mixed_gases", 25);
        AssertStacks(snapshot, "aluminum_ore", 25);
        AssertStacks(snapshot, "rare_earth_ore", 25);
        AssertStacks(snapshot, "phosphate_rock", 25);
        AssertStacks(snapshot, "copper_ore", 25);
        AssertStacks(snapshot, "quartz_rock", 25);
        AssertStacks(snapshot, "graphite_regolith", 25);
        AssertStacks(snapshot, "pale_cyan_crystal", 25);
        AssertStacks(snapshot, "cyan_white_crystal", 25);
        AssertStacks(snapshot, "emerald_green_crystal", 25);
        AssertStacks(snapshot, "hydrogen", 25);
        AssertStacks(snapshot, "oxygen", 25);
        AssertStacks(snapshot, "nitrogen", 25);
        AssertStacks(snapshot, "helium", 25);
        AssertStacks(snapshot, "titanium", 25);
        AssertStacks(snapshot, "lithium", 25);
        AssertStacks(snapshot, "aluminum", 25);
        AssertStacks(snapshot, "steel", 25);
        AssertStacks(snapshot, "uranium", 25);
        AssertStacks(snapshot, "rare_earth_elements", 25);
        AssertStacks(snapshot, "phosphate", 25);
        AssertStacks(snapshot, "organic_soil", 25);
        AssertStacks(snapshot, "copper", 25);
        AssertStacks(snapshot, "silicon", 25);
        AssertStacks(snapshot, "gallium", 25);
        AssertStacks(snapshot, "graphite", 25);
        AssertStacks(snapshot, "graphene", 25);
        AssertStacks(snapshot, "prismalith", 25);
        AssertStacks(snapshot, "luxorite", 25);
        AssertStacks(snapshot, "nyxonite", 25);
        AssertStacks(snapshot, "xenoglass", 25);
        AssertStacks(snapshot, "heliopax", 25);
    }

    private static void AssertStacks(InventorySnapshot inventory, string definition, params int[] expected)
    {
        var counts = new List<int>();
        foreach (var item in inventory.Slots)
            if (item?.DefinitionId == definition) counts.Add(item.Count);
        Assert.That(counts, Is.EquivalentTo(expected), definition);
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
            Assert.That(ship.EquipmentController.EquipmentSnapshot.MaxWeaponSlots, Is.EqualTo(3));
            Assert.That(ship.EquipmentController.EquipmentSnapshot.UsedWeaponSlots, Is.EqualTo(1));
            Assert.That(ship.EquipmentController.EquipmentSnapshot.FreeWeaponSlots, Is.EqualTo(2));
            Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_fixture")]!.DefinitionId, Is.EqualTo("basic_weapon_fixture"));
            Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_1")]!.ItemDefinition.CategoryId, Is.EqualTo("light_weapon"));
            for (var weapon = 2; weapon <= 9; weapon++)
                Assert.That(ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("weapon_" + weapon)], Is.Null);
            for (var index = 0; index < ship.EquipmentController.Definitions.Count; index++)
                if (ship.EquipmentController.Definitions[index].AcceptedCategory is "radar_scanner" or "tool_fixture" or "tool")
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
            var activated = false;
            Assert.That(hotbar.Activate(0, _ => Assert.Fail("Unexpected action binding."), request =>
            {
                var binding = (EquipmentAbilityHotbarBinding)request.Binding;
                Assert.That(ship.RequestAbility(abilities, binding.AbilityId,
                    AbilitySource.Equipment(binding.SlotKey, checked((long)sourceItem.Id.Value)), ship, 0),
                    Is.EqualTo(AbilityActivationResult.Accepted));
                activated = true;
            }), Is.EqualTo(HotbarResult.Success));
            Assert.That(activated, Is.True);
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
            world.ApproveSpawn(1, new("fighter"));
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
