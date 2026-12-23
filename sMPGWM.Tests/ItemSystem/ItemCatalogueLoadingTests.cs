using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ItemCatalogueLoadingTests
{
    [Test]
    public void AllCategoryIdsCanChangeWithoutChangingGameplayRules()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == ItemCatalogueLoader.CategorySource.FileName)
                foreach (var category in (JArray)document["Categories"]!)
                    category["Id"] = "custom_" + category["Id"];
            foreach (var id in document.SelectTokens("$..CategoryId"))
                ((JValue)id).Value = "custom_" + id;
        });

        var engine = data.Items.GetById("ion_thruster");
        Assert.That(engine, Is.TypeOf<EngineItemDefinition>());
        Assert.That(engine.CategoryId, Is.EqualTo("custom_engine"));
        Assert.That(data.ItemCategories.FirstForKind("engine").Id, Is.EqualTo(engine.CategoryId));
        Assert.That(data.Items.GetById("iron_ore"), Is.TypeOf<ResourceItemDefinition>());
        Assert.That(data.Items.GetById("repair_drone").ItemKind, Is.EqualTo("drone"));
        Assert.That(data.CraftingRecipes.GetById("steel_recipe").CategoryId, Is.EqualTo("custom_material"));
    }

    [Test]
    public void InvalidGroupPathNamesTheOwningCategoryDuringSchemaValidation()
    {
        var source = ItemCatalogueLoader.CategorySource;
        var document = Read(source);
        var category = GameplayTestData.Find((JArray)document["Categories"]!, "resource");
        category["DropGroups"]![0]!["DropTexturePath"] = "user://item_drops/../bad.png";
        var schema = File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", "items", source.SchemaName));
        var result = YamlParser.ValidateAndReturn(document.ToString(), schema,
            source.UserPath, source.SchemaPath);
        Assert.That(result.Error!.Message, Does.Contain("resource").And.Contain("DropTexturePath"));
    }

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

    private static JObject Read(CatalogueSource source) =>
        GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
}
