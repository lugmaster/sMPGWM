using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.LoadoutSystem;

[Category("Godot")]
public sealed class DefinitionLoadoutTests
{
    [Test]
    public void ToolsEquipAfterTheirFixtureAndRestoreTheirOwnGroupsAndCadence()
    {
        var catalogues = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "loadouts.yml") return;
            var starter = GameplayTestData.Find((JArray)document["Loadouts"]!, "starter");
            var equipment = (JArray)starter["Equipment"]!;
            equipment.Insert(0, new JObject { ["Slot"] = "tool_1", ["ItemId"] = "mining_laser_mk1" });
            equipment.Add(new JObject { ["Slot"] = "tool_fixture", ["ItemId"] = "advanced_tool_fixture" });
            equipment.Add(new JObject { ["Slot"] = "tool_2", ["ItemId"] = "repairing_laser_mk1" });
            starter["PrimaryTools"] = new JArray("tool_1");
            starter["SecondaryTools"] = new JArray("tool_2");
        });
        var definition = catalogues.Loadouts.GetById("starter");
        var world = new GameWorld { AuthoritativeItems = true,
            Loadout = new DefinitionLoadout(definition, catalogues.StartingInventories.GetById(definition.StartingInventoryId)) };
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
            root.AddChild(world);
            root.AddChild(restored);
            world.ApproveSpawn(1, new PlayerStartupData("fighter"));
            var equipment = world.Players[1].ControlledShip!.EquipmentController;
            var miningSlot = equipment.FindSlot("tool_1");
            var repairingSlot = equipment.FindSlot("tool_2");
            var snapshot = equipment.EquipmentSnapshot;
            var mining = snapshot.Slots[miningSlot]!;
            Assert.That(snapshot.MaxToolSlots, Is.EqualTo(9));
            Assert.That(snapshot.UsedToolSlots, Is.EqualTo(5));
            Assert.That(snapshot.UsedWeaponSlots, Is.EqualTo(1));
            Assert.That(snapshot.WeaponGroupConfiguration.TryGetBinding(miningSlot, mining.Id, out var miningGroup), Is.True);
            Assert.That(miningGroup.Primary && !miningGroup.Secondary, Is.True);
            Assert.That(snapshot.WeaponGroupConfiguration.TryGetBinding(repairingSlot, snapshot.Slots[repairingSlot]!.Id, out var repairingGroup), Is.True);
            Assert.That(repairingGroup.Secondary && !repairingGroup.Primary, Is.True);
            Assert.That(mining.ToolRuntimeState!.TryPulse(10, 0.5), Is.True);
            var captured = world.CaptureState(10, 0);
            restored.RestoreState(captured);
            var restoredEquipment = restored.Players[1].ControlledShip!.EquipmentController.EquipmentSnapshot;
            Assert.That(restoredEquipment.WeaponGroupConfiguration.Bindings, Is.EqualTo(snapshot.WeaponGroupConfiguration.Bindings));
            var restoredTool = restoredEquipment.Slots[miningSlot]!.ToolRuntimeState!;
            Assert.That(restoredTool.NextPulseTick, Is.EqualTo(40));
            Assert.That(restoredTool.Sequence, Is.EqualTo(1));
            Assert.That(restoredTool.TryPulse(39, 0.5), Is.False);
        }
        finally { restored.Clear(); restored.Free(); world.Clear(); world.Free(); }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void YamlInventoryAssociationSuppliesCargoWithoutConsumingEquippedItems(bool agent)
    {
        var catalogues = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "loadouts.yml")
                GameplayTestData.Find((JArray)document["Loadouts"]!, "starter")["StartingInventoryId"] = "development";
        });
        var definition = catalogues.Loadouts.GetById("starter");
        var inventory = catalogues.StartingInventories.GetById(definition.StartingInventoryId);
        var loadout = new DefinitionLoadout(definition, inventory);
        var world = new GameWorld { AuthoritativeItems = true, Loadout = loadout };
        try
        {
            ShipController ship;
            if (agent)
                ship = world.AgentSpawner.Spawn(new HostileSpawnRequest("fighter", Vector2.Zero, 0, 2, loadout));
            else
            {
                world.ApproveSpawn(1, new PlayerStartupData("fighter"));
                ship = world.Players[1].ControlledShip!;
            }
            var engine = ship.EquipmentController.EquipmentSnapshot.Slots[ship.EquipmentController.FindSlot("engine")]!;
            Assert.That(engine.DefinitionId, Is.EqualTo("ion_thruster"));
            Assert.That(loadout.InventoryId, Is.EqualTo("development"));
            foreach (var entry in inventory.Items)
            {
                long count = 0;
                foreach (var item in ship.InventoryController.InventorySnapshot.Slots)
                    if (item?.DefinitionId == entry.ItemId) count += item.Count;
                Assert.That(count, Is.EqualTo(entry.Quantity), entry.ItemId);
            }
            if (!agent)
            {
                var snapshot = ship.InventoryController.InventorySnapshot;
                world.ApproveSpawn(1, new PlayerStartupData("fighter"));
                Assert.That(ship.InventoryController.InventorySnapshot, Is.SameAs(snapshot));
            }
        }
        finally { world.Clear(); world.Free(); }
    }

    [TestCase("starter", "empty")]
    [TestCase("alien_fighter", "empty")]
    [TestCase("development", "development")]
    public void NamedLoadoutResolvesItsConfiguredInventory(string loadoutId, string inventoryId)
    {
        Assert.That(new DefinitionLoadout(loadoutId).InventoryId, Is.EqualTo(inventoryId));
    }
}
