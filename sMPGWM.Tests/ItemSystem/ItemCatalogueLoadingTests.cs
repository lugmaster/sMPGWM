using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ItemCatalogueLoadingTests
{
    [Test]
    public void TheFullSetOfItemCategoriesIsRequired()
    {
        var source = ItemCatalogueLoader.CategorySource;
        var document = Read(source);
        var categories = (JArray)document[source.RootKey]!;
        Assert.That(categories, Has.Count.EqualTo(24));
        GameplayTestData.Find(categories, "material").Remove();
        FileLoader.SchemaAssertions.AssertSchema(document, source.DefaultDirectory + source.SchemaName, false);
        var error = Assert.Throws<CatalogueLoadException>(() => ItemCatalogueLoader.LoadCategories(
            _ => document, _ => null!, ItemCatalogueLoader.LoadDropPresentations(Read)));
        Assert.That(error!.CatalogueSource, Is.EqualTo(source));
        Assert.That(error.Message, Does.Contain("Categories"));
    }

    [TestCase("drone", "kit")]
    [TestCase("kit", "drone")]
    [TestCase("materials", "products")]
    [TestCase("light_weapon", "medium_weapon")]
    public void CatalogueRejectsRowsFromAnotherSource(string file, string other)
    {
        var document = ItemSchemaTestData.OneItem(other);
        FileLoader.SchemaAssertions.AssertSchema(document, $"items/{file}.schema.yml", false);
        var categories = LoadCategories();
        var error = Assert.Throws<CatalogueLoadException>(() => ItemCatalogueLoader.LoadItems(
            source => source.FileName == file + ".yml" ? document : Read(source),
            categories, _ => null!, GameplayTestData.LoadWeapons()));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo(file + ".yml"));
        Assert.That(error.Message, Does.Contain("CategoryId").And.Contain((string)document["Items"]![0]!["Id"]!));
    }

    [Test]
    public void InvalidTexturePathNamesThePresentationDuringSchemaValidation()
    {
        var source = ItemCatalogueLoader.DropPresentationSource;
        var document = Read(source);
        var drop = GameplayTestData.Find((JArray)document[source.RootKey]!, "titanium_ore");
        drop["TexturePath"] = "user://item_drops/../bad.png";
        var schema = File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", source.SchemaName));
        var result = YamlParser.ValidateAndReturn(document.ToString(), schema,
            source.UserPath, source.SchemaPath);
        Assert.That(result.Error!.Message, Does.Contain("titanium_ore").And.Contain("TexturePath"));
    }

    [Test]
    public void SourcesPreserveOrderAndProduceTypedDefinitionsWithoutMutatingDocuments()
    {
        var reads = new List<string>();
        var expectedIds = new List<string>();
        var documents = new Dictionary<string, JObject>();
        var categories = LoadCategories();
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
        Assert.That(items.SourceFor("salvage_drones")!.FileName, Is.EqualTo("drone.yml"));
        Assert.That(items.SourceFor("health_kit")!.FileName, Is.EqualTo("kit.yml"));
        Assert.That(items.GetIndexById("health_kit"), Is.EqualTo(items.GetIndexById("battery_drones") + 1));
        Assert.That(items.GetById("repair_drone").StackLimit, Is.EqualTo(10));
        Assert.That(items.GetById("repair_drone").CategoryName, Is.EqualTo(categories.GetById("drone").DisplayName));
        Assert.That(items.GetById("cloaking_device").Abilities[0].AbilityId, Is.EqualTo("cloak"));
        Assert.That(((HightechItemDefinition)items.GetById("heavy_weapon_upgrade")).HeavyWeaponUpgrade, Is.True);
        Assert.That(reads, Has.Count.EqualTo(ItemCatalogueLoader.ItemSources.Count));
        for (var index = 0; index < reads.Count; index++)
            Assert.That(reads[index], Is.EqualTo(ItemCatalogueLoader.ItemSources[index].UserPath));
        foreach (var source in ItemCatalogueLoader.ItemSources)
            Assert.That(JToken.DeepEquals(documents[source.FileName], Read(source)), Is.True, source.FileName);
        Assert.Throws<NotSupportedException>(() => ((IList<ItemDefinition>)items.All).Clear());
    }

    [Test]
    public void DuplicateAcrossDocumentsNamesBothSourcesAndTheDefinition()
    {
        var categories = LoadCategories();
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
        var categories = LoadCategories();
        var error = Assert.Throws<CatalogueLoadException>(() => ItemCatalogueLoader.LoadItems(source =>
        {
            var document = Read(source);
            if (source.FileName == "hull.yml") document["Version"] = "unsupported";
            return document;
        }, categories, _ => null!, GameplayTestData.LoadWeapons()));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("hull.yml"));
        Assert.That(error.Message, Does.Contain("Version").And.Contain("mismatch"));
    }

    private static DefinitionSet<ItemCategoryDefinition> LoadCategories() =>
        ItemCatalogueLoader.LoadCategories(Read, _ => null!, ItemCatalogueLoader.LoadDropPresentations(Read));

    private static JObject Read(CatalogueSource source) =>
        GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
}
