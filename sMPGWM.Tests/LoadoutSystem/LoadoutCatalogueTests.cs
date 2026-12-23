using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;

namespace sMPGWM.Tests.LoadoutSystem;

public sealed class LoadoutCatalogueTests
{
    [Test]
    public void StarterHasOneVulcanAndAnUnassignedDeflector()
    {
        var catalogues = GameplayTestData.Load();
        var starter = catalogues.Loadouts.GetById("starter");
        var weapons = 0;
        string? generator = null;
        foreach (var entry in starter.Equipment)
        {
            if (entry.Slot == "shield_generator") generator = entry.ItemId;
            if (catalogues.Items.GetById(entry.ItemId) is not WeaponItemDefinition) continue;
            weapons++;
            Assert.That(entry.Slot, Is.EqualTo("weapon_1"));
            Assert.That(entry.ItemId, Is.EqualTo("vulcan_mk1"));
        }
        Assert.That(weapons, Is.EqualTo(1));
        Assert.That(starter.PrimaryWeapons, Is.EqualTo(new[] { "weapon_1" }));
        Assert.That(starter.SecondaryWeapons, Is.Empty);
        Assert.That(generator, Is.EqualTo("electromagnetic_deflector"));
        Assert.That(starter.SelectedAbilities, Is.Empty);
    }

    [Test]
    public void EditedEquipmentCargoAndAbilitySelectionAreLoadedFromDefinitions()
    {
        var catalogues = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "loadouts.yml")
            {
                var starter = GameplayTestData.Find((JArray)document["Loadouts"]!, "starter");
                starter["StartingCurrency"] = 4321;
                starter["StartingInventoryId"] = "development";
                starter["Equipment"]![0]!["ItemId"] = "impuls_thruster";
                starter["SelectedAbilities"] = new JArray(new JObject
                    { ["AbilityId"] = "shieldRecharge", ["Kind"] = "Equipment", ["Key"] = "shield_generator" });
            }
            if (file == "starting_inventories.yml")
                GameplayTestData.Find((JArray)document["StartingInventories"]!, "development")["Items"] =
                    new JArray(new JObject { ["ItemId"] = "iron_ore", ["Quantity"] = 42 });
        });
        var definition = catalogues.Loadouts.GetById("starter");
        var loadout = new DefinitionLoadout(definition, catalogues.StartingInventories.GetById(definition.StartingInventoryId));
        Assert.Throws<ArgumentException>(() => new DefinitionLoadout(definition, catalogues.StartingInventories.GetById("empty")));
        Assert.Multiple(() =>
        {
            Assert.That(catalogues.Loadouts.GetById("starter").Equipment[0].ItemId, Is.EqualTo("impuls_thruster"));
            Assert.That(loadout.StartingCurrency, Is.EqualTo(4321));
            Assert.That(loadout.InventoryId, Is.EqualTo("development"));
            Assert.That(catalogues.StartingInventories.GetById(definition.StartingInventoryId).Items[0].Quantity, Is.EqualTo(42));
            Assert.That(loadout.SelectedAbilities[0].AbilityId, Is.EqualTo("shieldRecharge"));
        });
    }

    [Test]
    public void UnknownStartingInventoryReferenceFailsDuringCatalogueAssembly()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "loadouts.yml") document["Loadouts"]![0]!["StartingInventoryId"] = "missing_inventory";
        }));
        Assert.That(error!.Message, Does.Contain("starting inventory").And.Contain("missing_inventory").And.Contain("loadouts.yml"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MissingOrNegativeStartingCurrencyIsRejected(bool missing)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "loadouts.yml") return;
            var row = (JObject)document["Loadouts"]![0]!;
            if (missing) row.Remove("StartingCurrency");
            else row["StartingCurrency"] = -1;
        }));
        Assert.That(error!.Message, Does.Contain("StartingCurrency"));
    }

    [TestCase("unknown_slot", "ion_thruster", "unknown slot")]
    [TestCase("engine", "steel_hull", "does not fit")]
    public void InvalidEquipmentFailsDuringCatalogueAssembly(string slot, string item, string message)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "loadouts.yml") return;
            var entry = document["Loadouts"]![0]!["Equipment"]![0]!;
            entry["Slot"] = slot;
            entry["ItemId"] = item;
        }));
        Assert.That(error!.Message, Does.Contain(message));
    }

    [Test]
    public void DuplicateSlotsAndOversizeWeaponsAreRejected()
    {
        foreach (var duplicate in new[] { true, false })
        {
            var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
            {
                if (file != "loadouts.yml") return;
                var equipment = (JArray)document["Loadouts"]![0]!["Equipment"]!;
                if (duplicate) equipment.Add(equipment[0].DeepClone());
                else equipment.Add(new JObject { ["Slot"] = "weapon_2", ["ItemId"] = "hercules_mk1" });
            }));
            Assert.That(error!.Message, Does.Contain(duplicate ? "duplicate slot" : "does not fit mount"));
        }
    }

    [TestCase("hightech_slot_2", "heavy_weapon_upgrade", "duplicate high-tech module")]
    [TestCase("hightech_slot_2", "heavy_weapon_upgrade_mk2", "duplicate high-tech module")]
    [TestCase("tool_1", "repairing_laser_mk1", "does not fit")]
    public void InvalidMountAndModuleCombinationsFailDuringLoad(string slot, string item, string reason)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "loadouts.yml") return;
            var development = GameplayTestData.Find((JArray)document["Loadouts"]!, "development");
            var equipment = (JArray)development["Equipment"]!;
            if (slot == "hightech_slot_2")
                equipment.Add(new JObject { ["Slot"] = "hightech_slot_1", ["ItemId"] = "heavy_weapon_upgrade" });
            equipment.Add(new JObject { ["Slot"] = slot, ["ItemId"] = item });
        }));
        Assert.That(error!.Message, Does.Contain(reason));
    }

    [Test]
    public void AbilityMustBeProvidedByItsConfiguredEquipment()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "loadouts.yml") return;
            var starter = GameplayTestData.Find((JArray)document["Loadouts"]!, "starter");
            starter["SelectedAbilities"] = new JArray(new JObject
                { ["AbilityId"] = "shieldRecharge", ["Kind"] = "Equipment", ["Key"] = "engine" });
        }));
        Assert.That(error!.Message, Does.Contain("shieldRecharge").And.Contain("not provided"));
    }

    [TestCase("unknown_item", 1L, "unknown_item")]
    [TestCase("ion_thruster", long.MaxValue, "capacity")]
    public void InvalidCargoFailsBeforeWorldPopulation(string item, long quantity, string message)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "starting_inventories.yml") return;
            document["StartingInventories"]![0]!["Items"] = new JArray(new JObject
                { ["ItemId"] = item, ["Quantity"] = quantity });
        }));
        Assert.That(error!.Message, Does.Contain(message));
    }

    [Test]
    public void DuplicateCargoRowsAreRejected()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "starting_inventories.yml") return;
            var items = (JArray)document["StartingInventories"]![1]!["Items"]!;
            items.Add(items[0].DeepClone());
        }));
        Assert.That(error!.Message, Does.Contain("duplicate item"));
    }

    [Test]
    public void MissingWeaponGroupMemberIsRejected()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "loadouts.yml") document["Loadouts"]![0]!["PrimaryWeapons"] = new JArray("weapon_9");
        }));
        Assert.That(error!.Message, Does.Contain("weapon group").And.Contain("weapon_9"));
    }
}
