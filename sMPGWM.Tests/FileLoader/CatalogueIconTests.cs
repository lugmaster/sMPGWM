using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.FileLoader;

[Category("Godot")]
public sealed class CatalogueIconTests
{
    [Test]
    public void PackagedYamlIconsResolveThroughCompleteCatalogueAssembly()
    {
        var documents = new Dictionary<string, JObject>();
        var catalogues = GameplayCatalogueLoader.Load(source =>
        {
            var document = Read(source);
            documents.Add(source.FileName, document);
            return document;
        }, IconReferences.Get, _ => true);

        var categoryKeys = new Dictionary<string, string>();
        foreach (var row in documents["item_category_definitions.yml"]["Categories"]!)
        {
            var id = (string)row["Id"]!;
            var key = (string?)row["Icon"] ?? "IconsOne.Software.WarningSignCircleQuestionMarkHelp";
            categoryKeys.Add(id, key);
            AssertIcon(catalogues.ItemCategories.GetById(id).Icon, key);
        }
        foreach (var source in ItemCatalogueLoader.ItemSources)
        foreach (var row in documents[source.FileName][source.RootKey]!)
        {
            var key = (string?)row["Icon"] ?? categoryKeys[(string)row["CategoryId"]!];
            AssertIcon(catalogues.Items.GetById((string)row["Id"]!).Icon, key);
        }
        foreach (var row in documents["ability_definitions.yml"]["AbilityDefinitions"]!)
            AssertIcon(catalogues.AbilityDefinitions.GetById((string)row["Id"]!).Icon, (string?)row["Icon"]);
        foreach (var row in documents["behaviour_definitions.yml"]["BehaviourDefinitions"]!)
            AssertIcon(catalogues.Behaviours.GetById((string)row["Id"]!).Icon, (string?)row["Icon"]);
    }

    [Test]
    public void SecondSetKeysWorkForCategoriesItemsAbilitiesAndBehaviours()
    {
        var catalogues = GameplayCatalogueLoader.Load(source =>
        {
            var document = Read(source);
            switch (source.FileName)
            {
                case "item_category_definitions.yml":
                    GameplayTestData.Find((JArray)document["Categories"]!, "battery")["Icon"] = "IconsTwo.Andymeneely.PoliceBadge";
                    break;
                case "battery.yml":
                    GameplayTestData.Find((JArray)document["Items"]!, "lithium_graphene_battery")["Icon"] = "IconsTwo.Andymeneely.Riposte";
                    break;
                case "ability_definitions.yml":
                    GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "salvageDrones")["Icon"] = "IconsTwo.Andymeneely.PoliceBadge";
                    break;
                case "behaviour_definitions.yml":
                    GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "disrupted")["Icon"] = "IconsTwo.Andymeneely.Riposte";
                    break;
            }
            return Validate(document, source);
        }, IconReferences.Get, _ => true);

        Assert.That(catalogues.ItemCategories.GetById("battery").Icon, Is.SameAs(IconsTwo.Andymeneely.PoliceBadge));
        Assert.That(catalogues.Items.GetById("lithium_graphite_battery").Icon, Is.SameAs(IconsTwo.Andymeneely.PoliceBadge));
        Assert.That(catalogues.Items.GetById("lithium_graphene_battery").Icon, Is.SameAs(IconsTwo.Andymeneely.Riposte));
        Assert.That(catalogues.AbilityDefinitions.GetById("salvageDrones").Icon!.IconTexture, Is.SameAs(IconsTwo.Andymeneely.PoliceBadge.IconTexture));
        Assert.That(catalogues.Behaviours.GetById("disrupted").Icon!.IconTexture, Is.SameAs(IconsTwo.Andymeneely.Riposte.IconTexture));
    }

    [Test]
    public void MissingCategoryIconUsesFirstSetFallbackAndItemsInheritIt()
    {
        var catalogues = GameplayCatalogueLoader.Load(source =>
        {
            var document = Read(source);
            if (source.FileName == "item_category_definitions.yml")
                GameplayTestData.Find((JArray)document["Categories"]!, "battery").Remove("Icon");
            return Validate(document, source);
        }, IconReferences.Get, _ => true);
        Assert.That(catalogues.ItemCategories.GetById("battery").Icon, Is.SameAs(IconsOne.Software.WarningSignCircleQuestionMarkHelp));
        Assert.That(catalogues.Items.GetById("lithium_graphite_battery").Icon, Is.SameAs(IconsOne.Software.WarningSignCircleQuestionMarkHelp));
    }

    private static void AssertIcon(IconDefinition? actual, string? key)
    {
        if (key == null)
        {
            Assert.That(actual, Is.Null);
            return;
        }
        Assert.That(key, Does.StartWith("IconsOne.").Or.StartWith("IconsTwo."));
        Assert.That(actual, Is.Not.Null, key);
        Assert.That(actual!.IconTexture, Is.SameAs(IconReferences.Get(key).IconTexture), key);
    }

    private static JObject Read(CatalogueSource source) =>
        GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);

    private static JObject Validate(JObject document, CatalogueSource source)
    {
        var schema = File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", source.DefaultDirectory + source.SchemaName));
        var result = YamlParser.ValidateAndReturn(document.ToString(), schema, source.FileName, source.SchemaName);
        Assert.That(result.IsSuccess, Is.True, result.Error?.ToDisplayString());
        return (JObject)result.Value!;
    }
}
