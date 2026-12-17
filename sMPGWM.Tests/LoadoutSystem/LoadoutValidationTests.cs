using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests.LoadoutSystem;

public sealed class LoadoutValidationTests
{
    [TestCase("Starter")]
    [TestCase("Development")]
    public void PackagedDefinitionsValidateThroughInterface(string name)
    {
        var loadout = CreateLoadout(name);
        var items = GameplayTestData.Load().Items;

        Assert.DoesNotThrow(() => loadout.ValidateDefinitions(items));
    }

    [TestCase("Starter")]
    [TestCase("Development")]
    public void MissingEquipmentReportsLoadoutNameSlotAndItem(string name)
    {
        var loadout = CreateLoadout(name);
        var engine = name == "Development" ? "impuls_thruster" : "ion_thruster";
        var items = Without(GameplayTestData.Load().Items, engine);

        var error = Assert.Throws<ArgumentException>(() => loadout.ValidateDefinitions(items));

        Assert.That(error!.Message, Does.Contain(name + " loadout").And.Contain("engine").And.Contain(engine));
    }

    [TestCase("Starter")]
    [TestCase("Development")]
    public void IncompatibleEquipmentPreservesSourceAndLoadoutName(string name)
    {
        var loadout = CreateLoadout(name);
        var items = GameplayTestData.Load().Items;
        var engine = name == "Development" ? "impuls_thruster" : "ion_thruster";
        var definitions = new ItemDefinition[items.All.Count];
        for (var index = 0; index < definitions.Length; index++)
            definitions[index] = items.All[index].Id == engine
                ? new ConsumableItemDefinition(engine, "Invalid engine", "Consumables", "", false, 1, null!) { Mass = 0, Targets = TargetCategories.Self }
                : items.All[index];
        var source = new CatalogueSource("invalid-items.yml", "items.schema.yml", "Items");
        var invalid = new DefinitionSet<ItemDefinition>(definitions, source);

        var error = Assert.Throws<CatalogueLoadException>(() => loadout.ValidateDefinitions(invalid));

        Assert.That(error!.CatalogueSource, Is.SameAs(source));
        Assert.That(error.Message, Does.Contain(name + " equipment").And.Contain(engine).And.Contain("engine"));
    }

    [Test]
    public void DevelopmentFixtureRemainsIndependentOfStarterMapping()
    {
        var items = Without(GameplayTestData.Load().Items, "advanced_tool_fixture");

        Assert.DoesNotThrow(() => CreateLoadout("Starter").ValidateDefinitions(items));
        var error = Assert.Throws<ArgumentException>(() => CreateLoadout("Development").ValidateDefinitions(items));

        Assert.That(error!.Message, Does.Contain("Development loadout").And.Contain("advanced_tool_fixture"));
    }

    [Test]
    public void DevelopmentAlsoValidatesInventoryOnlyItems()
    {
        var items = Without(GameplayTestData.Load().Items, "repair_drone");

        Assert.DoesNotThrow(() => CreateLoadout("Starter").ValidateDefinitions(items));
        var error = Assert.Throws<ArgumentException>(() => CreateLoadout("Development").ValidateDefinitions(items));

        Assert.That(error!.Message, Does.Contain("Development inventory").And.Contain("repair_drone"));
    }

    private static ILoadout CreateLoadout(string name)
    {
        var catalogues = GameplayTestData.Load();
        var id = name switch
        {
            "Starter" => "starter",
            "Development" => "development",
            _ => throw new ArgumentException("Unknown loadout: " + name)
        };
        var definition = catalogues.Loadouts.GetById(id);
        return new DefinitionLoadout(definition, catalogues.StartingInventories.GetById(definition.StartingInventoryId));
    }

    private static DefinitionSet<ItemDefinition> Without(DefinitionSet<ItemDefinition> items, string excluded)
    {
        var definitions = new ItemDefinition[items.All.Count - 1];
        var index = 0;
        foreach (var item in items.All)
            if (item.Id != excluded) definitions[index++] = item;
        return new(definitions, "items.yml");
    }
}
