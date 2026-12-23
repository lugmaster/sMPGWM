using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.FileLoader;

[Category("Godot")]
public sealed class CatalogueIconTests
{
    [Test]
    public void InventoryEquipmentIconsDistinguishWeaponTypesHullSizesAndShields()
    {
        var icons = new Dictionary<string, Godot.Texture2D>();
        foreach (var item in GameplayDefinitions.Current.Items.All)
        {
            var group = item switch
            {
                WeaponItemDefinition weapon when weapon.CategoryId != "turret" => weapon.Archetype,
                HullItemDefinition => item.CategoryId,
                ShieldGeneratorItemDefinition => item.Abilities[0].AbilityId,
                _ => null
            };
            if (group == null) continue;
            var icon = item.Icon!.IconTexture;
            if (!icons.TryAdd(group, icon)) Assert.That(icon, Is.SameAs(icons[group]), item.Id);
        }
        Assert.That(icons.Keys, Is.EquivalentTo(new[] { "Laser", "SMG", "Plasma", "RocketLauncher", "Canon",
            "light_hull", "medium_hull", "heavy_hull", "shieldBlock", "shieldRecharge" }));
        Assert.That(icons.Values, Is.Unique);
    }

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
        {
            var ability = catalogues.AbilityDefinitions.GetById((string)row["Id"]!);
            AssertIcon(ability.Icon, (string?)row["Icon"]);
            AssertIcon(ability.ActiveIcon, (string?)row["ActiveIcon"]);
        }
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
                    GameplayTestData.Find((JArray)document["AbilityDefinitions"]!, "cloak")["ActiveIcon"] = "IconsTwo.Andymeneely.Riposte";
                    break;
                case "behaviour_definitions.yml":
                    GameplayTestData.Find((JArray)document["BehaviourDefinitions"]!, "disrupted")["Icon"] = "IconsTwo.Andymeneely.Riposte";
                    break;
                default:
                    return document;
            }
            SchemaAssertions.AssertSchema(document, source.DefaultDirectory + source.SchemaName, true);
            return document;
        }, IconReferences.Get, _ => true);

        Assert.That(catalogues.ItemCategories.GetById("battery").Icon, Is.SameAs(IconsTwo.Andymeneely.PoliceBadge));
        Assert.That(catalogues.Items.GetById("lithium_graphite_battery").Icon, Is.SameAs(IconsTwo.Andymeneely.PoliceBadge));
        Assert.That(catalogues.Items.GetById("lithium_graphene_battery").Icon, Is.SameAs(IconsTwo.Andymeneely.Riposte));
        Assert.That(catalogues.AbilityDefinitions.GetById("salvageDrones").Icon!.IconTexture, Is.SameAs(IconsTwo.Andymeneely.PoliceBadge.IconTexture));
        Assert.That(catalogues.AbilityDefinitions.GetById("cloak").ActiveIcon!.IconTexture, Is.SameAs(IconsTwo.Andymeneely.Riposte.IconTexture));
        Assert.That(catalogues.Behaviours.GetById("disrupted").Icon!.IconTexture, Is.SameAs(IconsTwo.Andymeneely.Riposte.IconTexture));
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
}
