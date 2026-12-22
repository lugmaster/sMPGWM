using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.LoadoutSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests.LoadoutSystem;

public sealed class LoadoutValidationTests
{
    private GameplayCatalogues _data = null!;

    [OneTimeSetUp]
    public void Load() => _data = GameplayTestData.Load();

    [Test]
    public void DevelopmentCargoIncludesEveryAvailableItemAndTwoFullStacksOfStackables()
    {
        var inventoryId = _data.Loadouts.GetById("development").StartingInventoryId;
        var quantities = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (var entry in _data.StartingInventories.GetById(inventoryId).Items)
            quantities.Add(entry.ItemId, entry.Quantity);

        foreach (var item in _data.Items.All)
        {
            if (item.CategoryId == "turret") continue;
            var minimum = item.CanStack ? 2L * item.StackLimit : 1L;
            Assert.That(quantities.GetValueOrDefault(item.Id), Is.GreaterThanOrEqualTo(minimum), item.Id);
        }
    }

    [TestCase("Starter")]
    [TestCase("Development")]
    public void PackagedDefinitionsRequireTheirConfiguredEngine(string name)
    {
        var loadout = CreateLoadout(name);
        var items = _data.Items;

        Assert.DoesNotThrow(() => loadout.ValidateDefinitions(items));
        var engine = name == "Development" ? "impuls_thruster" : "ion_thruster";
        var missing = Without(items, engine);

        var error = Assert.Throws<ArgumentException>(() => loadout.ValidateDefinitions(missing));

        Assert.That(error!.Message, Does.Contain(name + " loadout").And.Contain("engine").And.Contain(engine));
    }

    [TestCase("Starter")]
    [TestCase("Development")]
    public void IncompatibleEquipmentPreservesSourceAndLoadoutName(string name)
    {
        var loadout = CreateLoadout(name);
        var items = _data.Items;
        var engine = name == "Development" ? "impuls_thruster" : "ion_thruster";
        var definitions = new ItemDefinition[items.All.Count];
        for (var index = 0; index < definitions.Length; index++)
            definitions[index] = items.All[index].Id == engine
                ? new ConsumableItemDefinition(engine, "Invalid engine", "Consumables", "", false, 1, null!)
                    { Mass = 0, Targets = TargetCategories.Self, EffectColor = Godot.Colors.White }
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
        var items = Without(_data.Items, "advanced_tool_fixture");

        Assert.DoesNotThrow(() => CreateLoadout("Starter").ValidateDefinitions(items));
        var error = Assert.Throws<ArgumentException>(() => CreateLoadout("Development").ValidateDefinitions(items));

        Assert.That(error!.Message, Does.Contain("Development loadout").And.Contain("advanced_tool_fixture"));
    }

    [Test]
    public void DevelopmentAlsoValidatesInventoryOnlyItems()
    {
        var items = Without(_data.Items, "repair_drone");

        Assert.DoesNotThrow(() => CreateLoadout("Starter").ValidateDefinitions(items));
        var error = Assert.Throws<ArgumentException>(() => CreateLoadout("Development").ValidateDefinitions(items));

        Assert.That(error!.Message, Does.Contain("Development inventory").And.Contain("repair_drone"));
    }

    private ILoadout CreateLoadout(string name)
    {
        var definition = _data.Loadouts.GetById(name.ToLowerInvariant());
        return new DefinitionLoadout(definition, _data.StartingInventories.GetById(definition.StartingInventoryId));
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
