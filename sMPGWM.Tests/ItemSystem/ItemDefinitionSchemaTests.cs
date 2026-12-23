using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using static sMPGWM.Tests.FileLoader.SchemaAssertions;
using static sMPGWM.Tests.ItemSystem.ItemSchemaTestData;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ItemDefinitionSchemaTests
{
    private const string CategorySchema = "items/item_category_schema.yml";

    [Test]
    public void CombinedCatalogueMatchesEachCategoryAndItsSharedFields()
    {
        var schema = ReadSchema("items/item_schema.yml");
        var definitions = schema["definitions"]!;
        var branches = (JArray)schema["properties"]!["Items"]!["items"]!["oneOf"]!;
        Assert.That(branches, Has.Count.EqualTo(ItemCatalogueLoader.ItemSources.Count));
        var common = definitions["engine"]!["properties"]!;
        var matched = new HashSet<JToken>();
        foreach (var reference in branches)
        {
            var properties = (JObject)Resolve(reference)["properties"]!;
            foreach (var property in properties.Properties())
                if (property.Value["$ref"] != null) property.Value = Resolve(property.Value);
        }

        foreach (var source in ItemCatalogueLoader.ItemSources)
        {
            var name = source.DefaultDirectory + source.SchemaName;
            var item = ReadSchema(name)["properties"]![source.RootKey]!["items"]!;
            var fields = item["properties"]!;
            var required = (JArray)item["required"]!;
            Assert.That(required, Does.Contain(new JValue("Mass")).And.Contain(new JValue("Description")), name);
            Assert.That(required, Does.Not.Contain(new JValue("Icon")), name);
            foreach (var key in new[] { "Mass", "Description", "Icon", "BehaviourGrants" })
                Assert.That(JToken.DeepEquals(fields[key], common[key]), Is.True, $"{name}: {key}");

            var matches = 0;
            foreach (var reference in branches)
            {
                var branch = Resolve(reference);
                if (!JToken.DeepEquals(item, branch)) continue;
                matched.Add(branch);
                matches++;
            }
            Assert.That(matches, Is.EqualTo(1), name);
        }
        Assert.That(matched, Has.Count.EqualTo(branches.Count));

        JToken Resolve(JToken reference) => definitions[((string)reference["$ref"]!)["#/definitions/".Length..]]!;
    }

    [TestCase(null)]
    [TestCase("' \t\r\n'")]
    public void ItemAndCategoryDescriptionsAreRequiredNonblankText(string? value)
    {
        var categories = GameplayTestData.Read("items/item_category_definitions.yml", CategorySchema);
        var document = OneItem("resources");
        foreach (var row in new[] { (JObject)categories["Categories"]![0]!, (JObject)document["Items"]![0]! })
        {
            if (value == null) row.Remove("Description");
            else row["Description"] = JToken.Parse(value);
        }
        AssertSchema(categories, CategorySchema, false);
        Assert.That(() => ItemTestData.ParseCategories(categories, _ => null!),
            Throws.InstanceOf<ArgumentException>().With.Message.Contains("Description"));
        AssertSchema(document, "items/resources.schema.yml", false);
        Assert.That(() => Parse(document), Throws.InstanceOf<ArgumentException>().With.Message.Contains("Description"));
    }

    [Test]
    public void PickupFieldsAreRejectedOnItems()
    {
        var document = OneItem("resources", "iron_ore");
        var row = (JObject)document["Items"]![0]!;
        row["DropSprite"] = "ore";
        AssertRejected(document, "resources");
        row.Remove("DropSprite");
        row["DropColor"] = new JArray(1, .5, 0);
        AssertRejected(document, "resources");
    }

    [Test]
    public void CategoryRequiresAValidIdAndItsOwnPresentationOrSubcategories()
    {
        var document = GameplayTestData.Read("items/item_category_definitions.yml", CategorySchema);
        var categories = (JArray)document["Categories"]!;
        var resource = GameplayTestData.Find(categories, "resource");
        var material = GameplayTestData.Find(categories, "material");
        var subcategories = resource["Subcategories"]!;
        resource.Remove("Subcategories");
        Reject();
        resource["Subcategories"] = new JArray();
        Reject();
        resource["Subcategories"] = subcategories;
        resource["DropPresentationId"] = "crate";
        Reject();
        resource.Remove("DropPresentationId");
        material.Remove("DropPresentationId");
        Reject();
        material["DropPresentationId"] = "crate";
        AssertSchema(document, CategorySchema, true);
        material["Id"] = "unknown_category";
        Reject();

        void Reject()
        {
            AssertSchema(document, CategorySchema, false);
            Assert.Catch<ArgumentException>(() => ItemTestData.ParseCategories(document, _ => null!));
        }
    }

    [TestCase("user://item_drops/no_pack.png")]
    [TestCase("user://item_drops/../other.png")]
    [TestCase("user://item_drops/pack/../other.png")]
    [TestCase("user://item_drops/pack/subfolder\\other.png")]
    [TestCase("res://other/ore.png")]
    [TestCase("res://assets/world/item_drops/ore.jpg")]
    [TestCase("C:/assets/ore.png")]
    public void PickupPathsRequirePngFilesInTheDropDirectories(string path)
    {
        var source = ItemCatalogueLoader.DropPresentationSource;
        var document = GameplayTestData.Read(source.FileName, source.SchemaName);
        var drop = GameplayTestData.Find((JArray)document[source.RootKey]!, "titanium_ore");
        drop["TexturePath"] = path;
        AssertSchema(document, source.SchemaName, false);
        Assert.That(() => ItemCatalogueLoader.LoadDropPresentations(_ => document),
            Throws.InstanceOf<ArgumentException>().With.Message.Contains("titanium_ore"));
    }

    [Test]
    public void PresentationRequiresATextureAndAllowsAnOptionalNormalizedRgbTint()
    {
        var source = ItemCatalogueLoader.DropPresentationSource;
        var document = GameplayTestData.Read(source.FileName, source.SchemaName);
        var drop = GameplayTestData.Find((JArray)document[source.RootKey]!, "titanium_ore");
        drop["Tint"] = new JArray(1, .5);
        Reject();
        drop["Tint"] = new JArray(1, .5, 1.1);
        Reject();
        drop.Remove("Tint");
        drop["TexturePath"] = "user://item_drops/pack_a/My ore.PNG";
        AssertSchema(document, source.SchemaName, true);
        var parsed = ItemCatalogueLoader.LoadDropPresentations(_ => document);
        Assert.That(parsed.GetById("titanium_ore").Tint, Is.Null);
        drop.Remove("TexturePath");
        Reject();

        void Reject()
        {
            AssertSchema(document, source.SchemaName, false);
            Assert.Catch<ArgumentException>(() => ItemCatalogueLoader.LoadDropPresentations(_ => document));
        }
    }

    [Test]
    public void UnknownCategoryCannotBeUsedInEitherItemSchemaOrTheParser()
    {
        var document = OneItem("materials");
        document["Items"]![0]!["CategoryId"] = "unknown_category";
        AssertSchema(document, "items/materials.schema.yml", false);
        AssertSchema(document, "items/item_schema.yml", false);
        Assert.That(() => Parse(document), Throws.InstanceOf<ArgumentException>().With.Message.Contains("CategoryId"));
    }

    [Test]
    public void ResourceRequiresASubcategoryFromItsOwnCategory()
    {
        var document = OneItem("resources", "iron_ore");
        var item = (JObject)document["Items"]![0]!;
        item.Remove("SubcategoryId");
        AssertRejected(document, "resources");
        AssertSchema(document, "items/item_schema.yml", false);
        item["SubcategoryId"] = "red_stardust";
        Assert.That(() => Parse(document), Throws.InstanceOf<ArgumentException>()
            .With.Message.Contains("red_stardust").And.Message.Contains("resource"));
    }

    [TestCase("resource")]
    [TestCase("material")]
    public void UnknownDropPresentationIdentifiesTheCategory(string categoryId)
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "item_category_definitions.yml") return;
            var category = GameplayTestData.Find((JArray)document["Categories"]!, categoryId);
            var owner = category["Subcategories"]?[0] ?? category;
            owner["DropPresentationId"] = "missing_drop";
        }));
        Assert.That(error!.Message, Does.Contain(categoryId).And.Contain("DropPresentationId").And.Contain("missing_drop"));
    }

    [Test]
    public void SubcategoryIdsMustBeUniqueWithinTheirCategory()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file != "item_category_definitions.yml") return;
            var resource = GameplayTestData.Find((JArray)document["Categories"]!, "resource");
            var entries = (JArray)resource["Subcategories"]!;
            entries.Add(GameplayTestData.Find(entries, "titanium_ore").DeepClone());
        }));
        Assert.That(error!.Message, Does.Contain("resource").And.Contain("duplicate").And.Contain("titanium_ore"));
    }

    [Test]
    public void DifferentItemsAndSubcategoriesCanShareOnePresentation()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "item_category_definitions.yml")
            {
                var resource = GameplayTestData.Find((JArray)document["Categories"]!, "resource");
                var entries = (JArray)resource["Subcategories"]!;
                entries.Add(new JObject { ["Id"] = "metals", ["DropPresentationId"] = "titanium_ore" });
            }
            if (file != "resources.yml") return;
            var items = (JArray)document["Items"]!;
            GameplayTestData.Find(items, "iron_ore")["SubcategoryId"] = "metals";
            GameplayTestData.Find(items, "copper_ore")["SubcategoryId"] = "metals";
        });
        var titanium = data.ItemDropPresentations.GetById("titanium_ore");
        Assert.That(titanium.TexturePath, Is.EqualTo("res://assets/world/item_drops/ore_drop.png"));
        Assert.That(titanium.Tint, Is.EqualTo(new Godot.Color(.5569f, .9137f, .9765f)));
        Assert.That(data.Items.GetById("iron_ore").SubcategoryId, Is.EqualTo("metals"));
        foreach (var id in new[] { "iron_ore", "copper_ore", "titanium_ore" })
            Assert.That(data.Items.GetById(id).DropPresentation, Is.SameAs(titanium));
        Assert.That(data.Items.GetById("steel").DropPresentation, Is.SameAs(data.ItemDropPresentations.GetById("crate")));
    }

    [Test]
    public void MaterialCatalogueRejectsAProductEvenThoughTheFieldsMatch()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "materials.yml")
                GameplayTestData.Find((JArray)document["Items"]!, "hydrogen")["CategoryId"] = "product";
        }));
        Assert.That(error!.Message, Does.Contain("materials.yml").And.Contain("hydrogen"));
    }

    [Test]
    public void ProductComponentsBelongToRecipesAndAreRejectedOnItems()
    {
        var document = OneItem("products");
        document["Items"]![0]!["RequiredComponents"] = new JArray(
            new JObject { ["ItemId"] = "copper", ["Quantity"] = 1 });
        AssertRejected(document, "products");
    }

    [Test]
    public void ShieldRecoveryRateIsRequiredAndIndependentOfNormalRegeneration()
    {
        var document = OneItem("shield_generator");
        var row = (JObject)document["Items"]![0]!;
        row.Remove("ShieldRecoveryPerSecond");
        AssertRejected(document, "shield_generator");
        row["ShieldRecoveryPerSecond"] = 0;
        AssertRejected(document, "shield_generator");
        row["ShieldRecoveryPerSecond"] = 13.75;
        var generator = (ShieldGeneratorItemDefinition)AssertAccepted(document, "shield_generator")[(string)row["Id"]!];
        Assert.That(generator.ShieldRecoveryPerSecond, Is.EqualTo(13.75));
    }

    [Test]
    public void SupplyConstructorsRequirePositiveFiniteAmounts()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AmmunitionSupplyDefinition(0, 1500));
        foreach (var amount in new[] { 0d, -1d, double.NaN, double.PositiveInfinity })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new AmmunitionSupplyDefinition(60, amount));
            Assert.Throws<ArgumentOutOfRangeException>(() => new EnergySupplyDefinition(amount));
        }
    }

    [Test]
    public void HightechModulesRejectStackingAndIncompatibleRuntimeSlots()
    {
        var document = OneItem("hightech_slot", "psionic_amplifier");
        var row = (JObject)document["Items"]![0]!;
        row["StackLimit"] = 2;
        AssertRejected(document, "hightech_slot");
        row.Remove("StackLimit");
        row["RuntimeSlots"]!["Count"] = 4;
        AssertRejected(document, "hightech_slot");
        row["RuntimeSlots"]!["Count"] = 3;
        AssertAccepted(document, "hightech_slot");
        row["RuntimeSlots"]!["CategoryId"] = "drone";
        Assert.Catch<ArgumentException>(() => Parse(document));
    }

    [TestCase("psionic_runtime")]
    [TestCase("drone")]
    [TestCase("kit")]
    public void SingleSkillItemsRequireOneCooldownAndOnlyConsumablesMayHaveEmptyCosts(string file)
    {
        var document = OneItem(file);
        var entries = (JArray)document["Items"]![0]!["Abilities"]!;
        var original = entries[0]!.DeepClone();
        entries.Clear();
        AssertRejected(document, file);
        entries.Add(original);
        entries.Add(original.DeepClone());
        AssertRejected(document, file);
        entries.RemoveAt(1);
        entries[0]!["CooldownMs"] = 0;
        AssertRejected(document, file);

        entries[0]!["CooldownMs"] = 1000;
        var entry = entries[0]!;
        entry["Costs"] = new JArray();
        if (file is "drone" or "kit") AssertAccepted(document, file);
        else AssertRejected(document, file);
        entry["Costs"] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = -1 });
        AssertRejected(document, file);
        entry["Costs"] = new JArray(new JObject { ["StatId"] = "health", ["Amount"] = 1 });
        AssertRejected(document, file);
    }

    [Test]
    public void BlastWeaponsRequireAnExplicitAreaSelectionEvenWhenEmpty()
    {
        var document = OneItem("medium_weapon", "rocket_launcher_mk1");
        var row = (JObject)document["Items"]![0]!;
        row.Remove("AffectedTargets");
        Assert.That(() => Parse(document), Throws.InstanceOf<ArgumentException>().With.Message.Contains("AffectedTargets"));
        row["AffectedTargets"] = new JArray();
        var weapon = (WeaponItemDefinition)AssertAccepted(document, "medium_weapon")["rocket_launcher_mk1"];
        Assert.That(weapon.AffectedTargets, Is.EqualTo(TargetCategories.None));
        row["AffectedTargets"] = new JArray("Allied", "Allied");
        AssertRejected(document, "medium_weapon");

        var cannon = Read("heavy_weapon");
        cannon["Items"]![0]!["AffectedTargets"] = new JArray("Enemy");
        Assert.That(() => Parse(cannon), Throws.InstanceOf<ArgumentException>().With.Message.Contains("AffectedTargets"));
    }

    [TestCase("drone", "repair_drone")]
    [TestCase("kit", "weapon_kit")]
    public void ConsumablesRequireAnRgbEffectColor(string file, string id)
    {
        var document = OneItem(file, id);
        var item = (JObject)document["Items"]![0]!;
        item.Remove("EffectColor");
        AssertRejected(document, file);
        item["EffectColor"] = new JArray(1, 0);
        AssertRejected(document, file);
        item["EffectColor"] = new JArray(0, 1.01, 1);
        AssertRejected(document, file);
        item["EffectColor"] = new JArray(0, 0.5, 1);
        var definitions = AssertAccepted(document, file);
        Assert.That(((ConsumableItemDefinition)definitions[id]).EffectColor, Is.EqualTo(new Godot.Color(0, .5f, 1)));
    }

    [Test]
    public void DronesRequireTargetsAndMaySpecifyAreaTargets()
    {
        var document = Read("drone");
        var drone = GameplayTestData.Find((JArray)document["Items"]!, "repair_drone");
        drone["Targets"] = new JArray("Hostile");
        AssertRejected(document, "drone");
        drone.Remove("Targets");
        AssertRejected(document, "drone");
        drone["Targets"] = new JArray("Allied");
        drone["Abilities"]![0]!["AbilityId"] = "delayedExplosion";
        drone["AffectedTargets"] = new JArray();
        var definitions = AssertAccepted(document, "drone");
        var item = (ConsumableItemDefinition)definitions["repair_drone"];
        Assert.That(item.Targets, Is.EqualTo(TargetCategories.Allied));
        Assert.That(item.AffectedTargets, Is.EqualTo(TargetCategories.None));
        Assert.That(((ConsumableItemDefinition)definitions["disrupter_drone"]).AffectedTargets, Is.Null);
    }

    [Test]
    public void KitsCannotOverrideSelfOrSpecifyAreaTargets()
    {
        var document = OneItem("kit", "weapon_kit");
        var kit = (JObject)document["Items"]![0]!;
        var definitions = AssertAccepted(document, "kit");
        Assert.That(((ConsumableItemDefinition)definitions["weapon_kit"]).Targets, Is.EqualTo(TargetCategories.Self));
        kit["Targets"] = new JArray("Self");
        AssertRejected(document, "kit");
        kit.Remove("Targets");
        kit["AffectedTargets"] = new JArray();
        AssertRejected(document, "kit");
    }

    [Test]
    public void IntegralNumericTokensAgreeBetweenSchemasAndParser()
    {
        var weaponDocument = WeaponDocument();
        weaponDocument["Items"]![0]!["Supply"]!["AmmoCapacity"] = 60d;
        var weapon = (WeaponItemDefinition)AssertAccepted(weaponDocument, "light_weapon")["vulcan_mk1"];
        Assert.That(((AmmunitionSupplyDefinition)weapon.Supply).AmmoCapacity, Is.EqualTo(60));

        var fixtureDocument = OneItem("tool_fixture");
        fixtureDocument["Items"]![0]!["ToolSlots"] = 9d;
        var fixtures = AssertAccepted(fixtureDocument, "tool_fixture");
        var fixtureId = (string)fixtureDocument["Items"]![0]!["Id"]!;
        Assert.That(((ToolFixtureItemDefinition)fixtures[fixtureId]).ToolSlots, Is.EqualTo(9));

        var resourceDocument = OneItem("resources");
        var resource = (JObject)resourceDocument["Items"]![0]!;
        resource.Remove("CanStack");
        resource["StackLimit"] = 2d;
        var resources = AssertAccepted(resourceDocument, "resources");
        Assert.That(resources[(string)resource["Id"]!].StackLimit, Is.EqualTo(2));

        weaponDocument["Items"]![0]!["Supply"]!["AmmoCapacity"] = (long)int.MaxValue + 1;
        AssertRejected(weaponDocument, "light_weapon");
    }

    [Test]
    public void CompleteCatalogueResolvesTypedItemsIndependentlyOfSourceDocuments()
    {
        var document = GameplayTestData.ReadItems();
        AssertSchema(document, "items/item_schema.yml", true);
        var definitions = Parse(document);
        Assert.That(definitions["replicator_engine"], Is.TypeOf<ProductItemDefinition>());
        Assert.That(definitions["silicon_conductor"].StackLimit, Is.EqualTo(5));
        foreach (var definition in definitions.Values)
        {
            Assert.That(definition.Mass, Is.GreaterThanOrEqualTo(0), definition.Id);
            Assert.That(double.IsFinite(definition.Mass), Is.True, definition.Id);
        }

        var vulcan = (WeaponItemDefinition)definitions["vulcan_mk1"];
        var laser = (WeaponItemDefinition)definitions["laser_mk1"];
        Assert.That(vulcan.Supply, Is.EqualTo(new AmmunitionSupplyDefinition(80, 1500)));
        Assert.That(laser.Supply, Is.EqualTo(new EnergySupplyDefinition(2)));
        Assert.That(vulcan.Damage, Is.EqualTo(2.8));
        Assert.That(vulcan.SpreadDegrees, Is.Zero);
        Assert.That(vulcan.SetBonusPercent, Is.EqualTo(10));
        Assert.That(laser.Damage, Is.EqualTo(4.15));
        Assert.That(laser.SpreadDegrees, Is.Zero);
        var row = GameplayTestData.Find((JArray)document["Items"]!, "vulcan_mk1");
        row["Damage"] = 500;
        row["Supply"]!["AmmoCapacity"] = 100;
        Assert.That(vulcan.Damage, Is.EqualTo(2.8));
        Assert.That(((AmmunitionSupplyDefinition)vulcan.Supply).AmmoCapacity, Is.EqualTo(80));
    }

    [Test]
    public void ConvertingAnAmmoWeaponToEnergyRequiresReplacingItsSupplyFields()
    {
        var document = WeaponDocument();
        var row = (JObject)document["Items"]![0]!;
        row.Remove("Supply");
        AssertRejected(document, "light_weapon");
        var supply = new JObject { ["Mode"] = "Ammunition", ["AmmoCapacity"] = 60 };
        row["Supply"] = supply;
        AssertRejected(document, "light_weapon");
        supply["ReloadDuration"] = 1500;
        AssertAccepted(document, "light_weapon");
        supply["Mode"] = "Energy";
        supply.Remove("AmmoCapacity");
        supply["EnergyPerShot"] = 1;
        AssertRejected(document, "light_weapon");
        supply.Remove("ReloadDuration");
        AssertAccepted(document, "light_weapon");
    }

    [TestCase("light_weapon")]
    [TestCase("heavy_weapon")]
    public void ProjectileDeliveryRequiresAProjectileAndHitscanRequiresRange(string category)
    {
        var document = WeaponDocument(category);
        var row = (JObject)document["Items"]![0]!;
        row["Targets"] = new JArray();
        AssertRejected(document, category);
        row["Targets"] = new JArray("Enemy", "Enemy");
        AssertRejected(document, category);
        row["Targets"] = new JArray("Enemy");
        row["ProjectileId"] = "heavy_canon_standard";
        AssertRejected(document, category);
        row["DeliveryType"] = "Projectile";
        row["PresentationId"] = "heavy_canon_standard";
        AssertRejected(document, category);
        row.Remove("Range");
        row["Supply"] = new JObject { ["Mode"] = "Energy", ["EnergyPerShot"] = 4 };
        var weapon = (WeaponItemDefinition)AssertAccepted(document, category)["vulcan_mk1"];
        Assert.That(weapon.DeliveryType, Is.EqualTo(WeaponDeliveryType.Projectile));
        Assert.That(weapon.Supply, Is.EqualTo(new EnergySupplyDefinition(4)));
        row.Remove("ProjectileId");
        AssertRejected(document, category);
        row["ProjectileId"] = "missing";
        Assert.That(() => Parse(document), Throws.InstanceOf<ArgumentException>().With.Message.Contains("ProjectileId"));
    }

    [Test]
    public void ProjectileWeaponsDefineTheirOwnDamageAndAffectedTargets()
    {
        const string category = "medium_weapon";
        var document = WeaponDocument(category);
        var row = (JObject)document["Items"]![0]!;
        row["DeliveryType"] = "Projectile";
        row.Remove("Range");
        row["ProjectileId"] = "standard_rocket";
        row["Targets"] = new JArray("Allied", "Enemy");
        row["AffectedTargets"] = new JArray("Self", "Neutral");
        row["PresentationId"] = "rocket_standard";
        row["Damage"] = 142.5;
        row["DamageSource"] = "explosive";
        var item = (WeaponItemDefinition)AssertAccepted(document, category)["vulcan_mk1"];
        Assert.That(item.Targets, Is.EqualTo(TargetCategories.Allied | TargetCategories.Enemy));
        Assert.That(item.AffectedTargets, Is.EqualTo(TargetCategories.Self | TargetCategories.Neutral));
        Assert.That(item.DamageSource, Is.EqualTo("explosive"));
        Assert.That(item.Damage, Is.EqualTo(142.5));
        row.Remove("Damage");
        AssertRejected(document, category);
        row["Damage"] = 120;
        row.Remove("DamageSource");
        AssertRejected(document, category);
    }

    [Test]
    public void OmittedSpreadDefaultsToZeroAndExplicitSpreadIsValidated()
    {
        var document = WeaponDocument();
        var row = (JObject)document["Items"]![0]!;
        row.Remove("SpreadDegrees");
        var definitions = AssertAccepted(document, "light_weapon");
        Assert.That(((WeaponItemDefinition)definitions["vulcan_mk1"]).SpreadDegrees, Is.Zero);
        row["SpreadDegrees"] = 5.5;
        definitions = AssertAccepted(document, "light_weapon");
        Assert.That(((WeaponItemDefinition)definitions["vulcan_mk1"]).SpreadDegrees, Is.EqualTo(5.5));
        foreach (var value in new[] { -1d, 181d })
        {
            row["SpreadDegrees"] = value;
            AssertRejected(document, "light_weapon");
        }
        row["SpreadDegrees"] = null;
        AssertRejected(document, "light_weapon");
    }

    [TestCase("Range")]
    [TestCase("EnergyConsumption")]
    public void RadarNeedsFiniteNonnegativeValues(string field)
    {
        var document = OneItem("radar_scanner");
        var row = (JObject)document["Items"]![0]!;
        row.Remove(field);
        AssertRejected(document, "radar_scanner");
        row[field] = -1;
        AssertRejected(document, "radar_scanner");
        row[field] = double.PositiveInfinity;
        Assert.Catch<ArgumentException>(() => Parse(document));
        row[field] = 0;
        AssertAccepted(document, "radar_scanner");
    }

    private static JObject WeaponDocument(string category = "light_weapon")
    {
        var document = OneItem("light_weapon", "vulcan_mk1");
        document["Items"]![0]!["CategoryId"] = category;
        return document;
    }
}
