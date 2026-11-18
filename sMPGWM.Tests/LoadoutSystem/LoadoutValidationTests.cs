using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;

namespace sMPGWM.Tests.LoadoutSystem;

public sealed class LoadoutValidationTests
{
    [TestCase("Starter")]
    [TestCase("Alien")]
    [TestCase("Development")]
    public void PackagedDefinitionsValidateThroughInterface(string name)
    {
        var loadout = CreateLoadout(name);
        var items = GameplayTestData.Load().Items;

        Assert.DoesNotThrow(() => loadout.ValidateDefinitions(items));
    }

    [TestCase("Starter")]
    [TestCase("Alien")]
    [TestCase("Development")]
    public void MissingEquipmentReportsLoadoutNameSlotAndItem(string name)
    {
        var loadout = CreateLoadout(name);
        var items = Without(GameplayTestData.Load().Items, "ion_thruster");

        var error = Assert.Throws<ArgumentException>(() => loadout.ValidateDefinitions(items));

        Assert.That(error!.Message, Does.Contain(name + " loadout").And.Contain("engine").And.Contain("ion_thruster"));
    }

    [TestCase("Starter")]
    [TestCase("Alien")]
    [TestCase("Development")]
    public void IncompatibleEquipmentPreservesSourceAndLoadoutName(string name)
    {
        var loadout = CreateLoadout(name);
        var items = GameplayTestData.Load().Items;
        var definitions = new ItemDefinition[items.All.Count];
        for (var index = 0; index < definitions.Length; index++)
            definitions[index] = items.All[index].Id == "ion_thruster"
                ? new ConsumableItemDefinition("ion_thruster", "Invalid engine", "Consumables", "", false, 1, null!) { Mass = 0 }
                : items.All[index];
        var source = new CatalogueSource("invalid-items.yml", "items.schema.yml", "Items");
        var invalid = new DefinitionSet<ItemDefinition>(definitions, source);

        var error = Assert.Throws<CatalogueLoadException>(() => loadout.ValidateDefinitions(invalid));

        Assert.That(error!.CatalogueSource, Is.SameAs(source));
        Assert.That(error.Message, Does.Contain(name + " equipment").And.Contain("ion_thruster").And.Contain("engine"));
    }

    [Test]
    public void DevelopmentFixtureRemainsIndependentOfStarterAndAlienMappings()
    {
        var items = Without(GameplayTestData.Load().Items, "advanced_weapon_fixture");

        Assert.DoesNotThrow(() => CreateLoadout("Starter").ValidateDefinitions(items));
        Assert.DoesNotThrow(() => CreateLoadout("Alien").ValidateDefinitions(items));
        var error = Assert.Throws<ArgumentException>(() => CreateLoadout("Development").ValidateDefinitions(items));

        Assert.That(error!.Message, Does.Contain("Development loadout").And.Contain("advanced_weapon_fixture"));
    }

    [Test]
    public void DevelopmentAlsoValidatesInventoryOnlyItems()
    {
        var items = Without(GameplayTestData.Load().Items, "fusion_reactor");

        Assert.DoesNotThrow(() => CreateLoadout("Starter").ValidateDefinitions(items));
        Assert.DoesNotThrow(() => CreateLoadout("Alien").ValidateDefinitions(items));
        var error = Assert.Throws<ArgumentException>(() => CreateLoadout("Development").ValidateDefinitions(items));

        Assert.That(error!.Message, Does.Contain("Development inventory").And.Contain("fusion_reactor"));
    }

    private static ILoadout CreateLoadout(string name) => name switch
    {
        "Starter" => new StartLoadout(),
        "Alien" => new AlienFighterLoadout(),
        "Development" => new DevelopmentLoadout(),
        _ => throw new ArgumentException("Unknown loadout: " + name)
    };

    private static DefinitionSet<ItemDefinition> Without(DefinitionSet<ItemDefinition> items, string excluded)
    {
        var definitions = new ItemDefinition[items.All.Count - 1];
        var index = 0;
        foreach (var item in items.All)
            if (item.Id != excluded) definitions[index++] = item;
        return new(definitions, "items.yml");
    }
}
