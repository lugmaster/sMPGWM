using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.ItemSystem;

public sealed class EquipmentModifierCatalogueTests
{
    [Test]
    public void BundledDefinitionsConnectEquipmentTiersQualitiesAndInertIngredients()
    {
        var data = GameplayTestData.Load();
        Assert.That(data.Items.GetById("laser_mk1").Tier, Is.EqualTo(1));
        Assert.That(data.Items.GetById("laser_mk2").Tier, Is.EqualTo(2));
        Assert.That(data.ItemCategories.GetById("light_weapon").EquipmentCategoryId, Is.EqualTo("weapon"));
        var expected = new[] { (0, 0), (1, 0), (1, 1), (2, 1), (2, 2) };
        for (var tier = 1; tier <= expected.Length; tier++)
        {
            var definition = data.EquipmentTiers.GetByTier(tier);
            Assert.That((definition.ShardSlots, definition.StardustSlots), Is.EqualTo(expected[tier - 1]));
        }
        var pristine = data.ShardQualities.GetById("pristine");
        Assert.That(pristine.ModifierSlots, Is.EqualTo(new[] { new ModifierSlotDefinition(1, 2), new ModifierSlotDefinition(2, 3) }));
        Assert.That(data.StardustQualities.GetById("radiant").ModifierSlots, Is.EqualTo(pristine.ModifierSlots));
        Assert.That(data.Modifiers.GetById("energy_per_shot_decreased").TierValues[1], Is.EqualTo(-0.05));
        foreach (var item in data.Items.All)
        {
            var category = data.ItemCategories.GetById(item.CategoryId);
            Assert.That(item.Tier.HasValue, Is.EqualTo(category.EquipmentCategoryId != null), item.Id);
            if (item is not IngredientItemDefinition ingredient) continue;
            Assert.That(item.CanStack, Is.False);
            Assert.That(item.StackLimit, Is.EqualTo(1));
            Assert.That(item.AbilityIds, Is.Empty);
            Assert.That(item.BehaviourGrants, Is.Empty);
            var operation = item is ShardItemDefinition ? EquipmentModifierOperation.Flat : EquipmentModifierOperation.Increased;
            foreach (var id in ingredient.OfferedModifierIds)
                Assert.That(data.Modifiers.GetById(id).Operation, Is.EqualTo(operation), id);
        }
        Assert.That(data.Items.GetById("pale_cyan_shard"), Is.TypeOf<ShardItemDefinition>());
        Assert.That(data.Items.GetById("red_stardust"), Is.TypeOf<StardustItemDefinition>());
        Assert.Throws<NotSupportedException>(() => ((IList<double>)data.Modifiers.GetById("health_flat").TierValues).Clear());
        Assert.Throws<NotSupportedException>(() => ((IList<ModifierSlotDefinition>)pristine.ModifierSlots).Clear());
    }

    [TestCase("modifier_definitions.yml", "ModifierDefinitions", "StatId")]
    [TestCase("equipment_category_definitions.yml", "EquipmentCategoryDefinitions", "AdditionalModifierIds")]
    [TestCase("shard_definitions.yml", "ShardDefinitions", "OfferedModifierIds")]
    [TestCase("stardust_definition.yml", "StardustDefinitions", "OfferedModifierIds")]
    [TestCase("item_category_definitions.yml", "Categories", "EquipmentCategoryId")]
    public void UnknownReferencesNameTheirSource(string file, string root, string field)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => Load((source, document) =>
        {
            if (source.FileName != file) return;
            var row = document[root]![0]!;
            if (row[field] is JArray ids) ids.Add("missing_reference");
            else row[field] = "missing_reference";
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo(file));
        Assert.That(error.Message, Does.Contain(field).And.Contain("missing_reference"));
    }

    [TestCase("shard_definitions.yml", "ShardDefinitions", "health_increased")]
    [TestCase("stardust_definition.yml", "StardustDefinitions", "health_flat")]
    public void IngredientPoolsRejectTheOtherOperation(string file, string root, string modifier)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => Load((source, document) =>
        {
            if (source.FileName == file) document[root]![0]!["OfferedModifierIds"] = new JArray(modifier);
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo(file));
        Assert.That(error.Message, Does.Contain(modifier));
    }

    [TestCase("shield_damage_flat", "Increased", "Flat")]
    [TestCase("armor_penetration_flat", "Increased", "Flat")]
    [TestCase("projectile_mobility_increased", "Flat", "Increased")]
    public void WeaponModifiersRequireTheCorrectOperation(string id, string invalid, string required)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => Load((source, document) =>
        {
            if (source.FileName == "modifier_definitions.yml")
                GameplayTestData.Find((JArray)document["ModifierDefinitions"]!, id)["Operation"] = invalid;
        }));
        Assert.That(error!.Message, Does.Contain(id).And.Contain("must use " + required));
    }

    [TestCase("shard_quality_definitions.yml", "ShardQualityDefinitions")]
    [TestCase("stardust_quality_definitions.yml", "StardustQualityDefinitions")]
    public void QualityTiersMustExistInEveryOfferedModifier(string file, string root)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => Load((source, document) =>
        {
            if (source.FileName == file) document[root]![0]!["ModifierSlots"]![0]!["Tier"] = 3;
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo(file));
        Assert.That(error.Message, Does.Contain("TierValues"));
    }

    [TestCase("Tier", "null")]
    [TestCase("Tier", "1.5")]
    [TestCase("Tier", "1.0")]
    [TestCase("Tier", "true")]
    [TestCase("Tier", "0")]
    public void EquipmentRequiresAnIntegerTier(string field, string json)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => Load((source, document) =>
        {
            if (source.FileName == "light_weapon.yml") document["Items"]![0]![field] = JToken.Parse(json);
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo("light_weapon.yml"));
        Assert.That(error.Message, Does.Contain("Tier"));
    }

    [Test]
    public void EquipmentTierMustResolveAndCannotBeDuplicated()
    {
        var missing = Assert.Throws<CatalogueLoadException>(() => Load((source, document) =>
        {
            if (source.FileName == "equipment_tier_definitions.yml") document["EquipmentTierDefinitions"]![1]!.Remove();
        }));
        Assert.That(missing!.Message, Does.Contain("unknown Tier '2'"));
        var duplicate = Assert.Throws<CatalogueLoadException>(() => Load((source, document) =>
        {
            if (source.FileName == "equipment_tier_definitions.yml") document["EquipmentTierDefinitions"]![1]!["Tier"] = 1;
        }));
        Assert.That(duplicate!.CatalogueSource.FileName, Is.EqualTo("equipment_tier_definitions.yml"));
        Assert.That(duplicate.Message, Does.Contain("duplicate"));
    }

    [TestCase("equipment_tier_definitions.yml", "EquipmentTierDefinitions", "ShardSlots")]
    [TestCase("equipment_tier_definitions.yml", "EquipmentTierDefinitions", "StardustSlots")]
    public void IngredientSlotCountsMustBeIntegers(string file, string root, string field)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => Load((source, document) =>
        {
            if (source.FileName == file) document[root]![0]![field] = 0.5;
        }));
        Assert.That(error!.Message, Does.Contain(field));
    }

    [TestCase("Tier")]
    [TestCase("Slots")]
    public void QualitySlotEntriesMustBeIntegers(string field)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => Load((source, document) =>
        {
            if (source.FileName == "shard_quality_definitions.yml")
                document["ShardQualityDefinitions"]![0]!["ModifierSlots"]![0]![field] = 1.5;
        }));
        Assert.That(error!.Message, Does.Contain(field));
    }

    [TestCase("Version", "2.0")]
    [TestCase("Version", "1.0")]
    [TestCase("Version", "3.8")]
    [TestCase("Version", "4.0.1")]
    [TestCase("SchemaVersion", "3.0")]
    [TestCase("SchemaVersion", "4.1")]
    public void UnsupportedVersionsAreRejected(string field, string version)
    {
        Assert.Throws<CatalogueLoadException>(() => Load((_, document) => document[field] = version));
    }

    [Test]
    public void CurrentMajorVersionAcceptsDesignerRevisions()
    {
        var data = Load((_, document) => document["Version"] = "4.12");
        Assert.That(data.EquipmentTiers.GetByTier(5).StardustSlots, Is.EqualTo(2));
    }

    private static GameplayCatalogues Load(Action<CatalogueSource, JObject> edit) => GameplayCatalogueLoader.Load(source =>
    {
        var document = GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
        edit(source, document);
        return document;
    }, _ => null!, _ => true);
}
