using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ItemCatalogueLoadingTests
{
    [Test]
    public void SourcesPreserveOrderAndProduceTypedDefinitionsWithoutMutatingDocuments()
    {
        var reads = new List<string>();
        var expectedIds = new List<string>();
        var documents = new Dictionary<string, JObject>();
        var categories = ItemCatalogueLoader.LoadCategories(Read, _ => null!);
        var items = ItemCatalogueLoader.LoadItems(source =>
        {
            reads.Add(source.UserPath);
            var document = Read(source);
            documents.Add(source.FileName, document);
            foreach (var row in (JArray)document[source.RootKey]!) expectedIds.Add((string)row["Id"]!);
            return document;
        }, categories, _ => null!, GameplayTestData.LoadWeapons());
        Assert.That(items.All.Count, Is.EqualTo(expectedIds.Count));
        for (var index = 0; index < expectedIds.Count; index++)
            Assert.That(items.All[index].Id, Is.EqualTo(expectedIds[index]));
        Assert.That(items.GetById("ion_thruster"), Is.TypeOf<EngineItemDefinition>());
        Assert.That(items.GetById("repair_drone").StackLimit, Is.EqualTo(10));
        Assert.That(reads, Is.EqualTo(new[]
        {
            "user://config/items/engine.yml", "user://config/items/hull.yml", "user://config/items/shield_generator.yml",
            "user://config/items/reactor.yml", "user://config/items/light_weapon.yml", "user://config/items/medium_weapon.yml",
            "user://config/items/heavy_weapon.yml", "user://config/items/consumable.yml", "user://config/items/psionic_runtime.yml", "user://config/items/resources.yml", "user://config/items/materials.yml",
            "user://config/items/products.yml",
            "user://config/items/battery.yml", "user://config/items/hightech_slot.yml",
            "user://config/items/radar_scanner.yml",
            "user://config/items/tool_fixture.yml", "user://config/items/mining_laser.yml", "user://config/items/repairing_laser.yml",
            "user://config/items/shard_definitions.yml", "user://config/items/stardust_definition.yml"
        }));
        foreach (var source in ItemCatalogueLoader.ItemSources)
            Assert.That(JToken.DeepEquals(documents[source.FileName], Read(source)), Is.True, source.FileName);
        Assert.Throws<NotSupportedException>(() => ((IList<ItemDefinition>)items.All).Clear());
    }

    [Test]
    public void DuplicateAcrossDocumentsNamesBothSourcesAndTheDefinition()
    {
        var categories = ItemCatalogueLoader.LoadCategories(Read, _ => null!);
        var error = Assert.Throws<CatalogueLoadException>(() => ItemCatalogueLoader.LoadItems(source =>
        {
            var document = Read(source);
            if (source.FileName == "hull.yml") document[source.RootKey]![0]!["Id"] = "ion_thruster";
            return document;
        }, categories, _ => null!, GameplayTestData.LoadWeapons()));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("hull.yml"));
        Assert.That(error.Message, Does.Contain("hull.yml").And.Contain("engine.yml").And.Contain("ion_thruster"));
    }

    [Test]
    public void MismatchedVersionNamesTheActualSource()
    {
        var categories = ItemCatalogueLoader.LoadCategories(Read, _ => null!);
        var error = Assert.Throws<CatalogueLoadException>(() => ItemCatalogueLoader.LoadItems(source =>
        {
            var document = Read(source);
            if (source.FileName == "hull.yml") document["Version"] = "unsupported";
            return document;
        }, categories, _ => null!, GameplayTestData.LoadWeapons()));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("hull.yml"));
        Assert.That(error.Message, Does.Contain("Version").And.Contain("mismatch"));
    }

    [Test]
    public void CraftingContainsResourcesMaterialsAndProducts()
    {
        var categories = ItemCatalogueLoader.LoadCategories(Read, _ => null!);
        var tabs = ItemCatalogueLoader.LoadTabs(Read, _ => null!);
        var items = ItemCatalogueLoader.LoadItems(Read, categories, _ => null!, GameplayTestData.LoadWeapons());
        Assert.That(tabs.GetById("crafting").DisplayName, Is.EqualTo("Crafting"));
        Assert.That(categories.GetById("resource").TabCategoryId, Is.EqualTo("crafting"));
        Assert.That(categories.GetById("material").TabCategoryId, Is.EqualTo("crafting"));
        Assert.That(categories.GetById("product").TabCategoryId, Is.EqualTo("crafting"));
        var resources = 0;
        var materials = 0;
        var products = 0;
        foreach (var item in items.All)
        {
            if (item is ResourceItemDefinition) resources++;
            if (item is ProductItemDefinition)
            {
                products++;
                Assert.That(item.CanStack, Is.True);
                Assert.That(item.StackLimit, Is.EqualTo(5));
                Assert.That(item.Icon, Is.SameAs(categories.GetById("product").Icon));
                Assert.That(item.CategoryId, Is.EqualTo("product"));
                Assert.That(item.Mass, Is.GreaterThan(0));
                Assert.That(items.SourceFor(item.Id)!.FileName, Is.EqualTo("products.yml"));
            }
            if (item is MaterialItemDefinition)
            {
                materials++;
                Assert.That(item.CanStack, Is.True);
                Assert.That(item.Mass, Is.GreaterThan(0));
            }
        }
        Assert.That(resources, Is.EqualTo(18));
        Assert.That(materials, Is.EqualTo(22));
        Assert.That(products, Is.EqualTo(5));
        Assert.That(items.GetById("silicon_conductor").Mass, Is.EqualTo(1));
    }

    private static JObject Read(CatalogueSource source) =>
        GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
}
