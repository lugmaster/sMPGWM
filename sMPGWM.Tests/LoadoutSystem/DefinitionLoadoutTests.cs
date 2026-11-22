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
    [TestCase(false)]
    [TestCase(true)]
    public void YamlInventoryAssociationSuppliesCargoWithoutConsumingEquippedItems(bool agent)
    {
        var catalogues = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "Loadouts.yml")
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
