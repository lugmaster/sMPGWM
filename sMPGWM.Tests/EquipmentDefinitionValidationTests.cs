using sMPGWM.Scripts.EquipmentSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.StatSystem;

namespace sMPGWM.Tests;

public sealed class EquipmentDefinitionValidationTests
{
    [Test]
    public void PackagedShipAndItemCombinationsAreValid()
    {
        Assert.DoesNotThrow(() => EquipmentDefinitionValidator.Validate(Ships(), Items()));
    }

    [Test]
    public void IndividuallyValidMovementCannotOverflowWithShipModifier()
    {
        var items = Items();
        for (var i = 0; i < items.Length; i++)
            if (items[i] is EngineItemDefinition engine) items[i] = engine with { Speed = float.MaxValue };
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        foreach (var ship in document["Ships"]!) ship["StatModifiers"]!["Speed"] = float.MaxValue;
        var ships = GameplayTestData.LoadShips(document).All;
        var error = Assert.Catch<ArgumentException>(() => EquipmentDefinitionValidator.Validate(ships, items));
        Assert.That(error!.Message, Does.Contain("ship").And.Contain("item").And.Contain("Movement"));
    }

    [Test]
    public void IndividuallyValidComponentsCannotExceedCombinedMassLimit()
    {
        var items = Items();
        for (var i = 0; i < items.Length; i++)
            if (items[i] is EngineItemDefinition or HullItemDefinition)
                items[i] = items[i] with { Mass = (double)float.MaxValue / 3 };
        var error = Assert.Catch<ArgumentException>(() => EquipmentDefinitionValidator.Validate(Ships(), items));
        Assert.That(error!.Message, Does.Contain("combined equipment mass"));
    }

    [Test]
    public void OnlyTwoWeaponsCanContributeToMass()
    {
        var items = Items();
        for (var i = 0; i < items.Length; i++)
            if (items[i] is WeaponItemDefinition) items[i] = items[i] with { Mass = (double)float.MaxValue / 3 };
        var error = Assert.Catch<ArgumentException>(() => EquipmentDefinitionValidator.Validate(Ships(), items));
        Assert.That(error!.Message, Does.Contain("combined equipment mass"));
        for (var i = 0; i < items.Length; i++)
            if (items[i] is WeaponItemDefinition weapon) items[i] = weapon with { Mass = (double)float.MaxValue / 5 };
        Assert.DoesNotThrow(() => EquipmentDefinitionValidator.Validate(Ships(), items));
    }

    [Test]
    public void HightechBonusesCannotOverflowAnInstalledReactor()
    {
        var items = Items();
        for (var i = 0; i < items.Length; i++)
            if (items[i] is HightechItemDefinition { Id: "energy_balancer" } module)
                items[i] = module with { EnergyProductionFraction = double.MaxValue };
        var error = Assert.Catch<ArgumentException>(() => EquipmentDefinitionValidator.Validate(Ships(), items));
        Assert.That(error!.Message, Does.Contain("combined energy production"));
    }

    [Test]
    public void HightechModuleCanProvideAFreeSkillWithoutADelay()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "hightech_slot.yml") return;
            var items = (Newtonsoft.Json.Linq.JArray)document["Items"]!;
            var entry = GameplayTestData.Find(items, "cloaking_device")["Abilities"]![0]!;
            entry["Costs"] = new Newtonsoft.Json.Linq.JArray();
            entry["CooldownMs"] = 0;
        });
        var skill = data.Items.GetById("cloaking_device").Abilities[0];
        Assert.That(skill.AbilityId, Is.EqualTo("cloak"));
        Assert.That(skill.EnergyCost, Is.Zero);
        Assert.That(skill.CooldownTicks, Is.Zero);
    }

    [Test]
    public void IndividuallyValidEnergyDemandsCannotOverflowTogether()
    {
        var items = Items();
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i] is EngineItemDefinition engine) items[i] = engine with { EnergyConsumption = double.MaxValue / 2 };
            if (items[i] is BatteryItemDefinition battery) items[i] = battery with { EnergyConsumption = double.MaxValue / 2 };
        }
        var error = Assert.Catch<ArgumentException>(() => EquipmentDefinitionValidator.Validate(Ships(), items));
        Assert.That(error!.Message, Does.Contain("combined energy demand with afterburner"));
    }

    [TestCase(-1)]
    [TestCase(10)]
    public void FixtureRangeIsEnforcedWhenConstructingOrCopying(int slots)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new ToolFixtureItemDefinition("test", "test", "test", "", false, 1, null!)
            { Mass = 0, ToolSlots = slots });
        var fixture = new ToolFixtureItemDefinition("test", "test", "test", "", false, 1, null!)
            { Mass = 0, ToolSlots = 9 };
        Assert.Throws<ArgumentOutOfRangeException>(() => _ = fixture with { ToolSlots = slots });
        Assert.That(fixture.ToolSlots, Is.EqualTo(9));
    }

    [Test]
    public void CombinedSensorDemandCannotOverflow()
    {
        var items = Items();
        for (var i = 0; i < items.Length; i++)
        {
            if (items[i] is RadarScannerItemDefinition radar) items[i] = radar with { EnergyConsumption = double.MaxValue };
            if (items[i] is EngineItemDefinition engine) items[i] = engine with { EnergyConsumption = double.MaxValue / 2 };
        }
        var error = Assert.Catch<ArgumentException>(() => EquipmentDefinitionValidator.Validate(Ships(), items));
        Assert.That(error!.Message, Does.Contain("combined energy demand"));
    }

    private static ItemDefinition[] Items()
    {
        var categories = ItemTestData.ParseCategories(
            GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml"), _ => null!);
        var items = ItemTestData.ParseItems(GameplayTestData.ReadItems(), categories, _ => null!);
        var result = new ItemDefinition[items.Count];
        items.Values.CopyTo(result, 0);
        return result;
    }

    private static ShipDefinition[] Ships()
    {
        var ships = GameplayTestData.LoadShips().All;
        var result = new ShipDefinition[ships.Count];
        var index = 0;
        foreach (var ship in ships) result[index++] = ship;
        return result;
    }
}
