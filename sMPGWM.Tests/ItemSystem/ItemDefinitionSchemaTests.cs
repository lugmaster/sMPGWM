using System.Collections;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using static sMPGWM.Tests.ItemSystem.ItemSchemaTestData;

namespace sMPGWM.Tests.ItemSystem;

public sealed class ItemDefinitionSchemaTests
{
    [Test]
    public void ProductsLoadAsTypedItemsThroughBothSchemas()
    {
        var document = GameplayTestData.Read("items/products.yml", "items/products.schema.yml");
        var definitions = AssertAccepted(document, "products");
        foreach (var definition in definitions.Values)
            Assert.That(definition, Is.TypeOf<ProductItemDefinition>(), definition.Id);
        Assert.That(definitions["replicator_engine"].CategoryId, Is.EqualTo("product"));
        Assert.That(definitions["silicon_conductor"].StackLimit, Is.EqualTo(5));
    }

    [Test]
    public void ProductComponentsBelongToRecipesAndAreRejectedOnItems()
    {
        var document = GameplayTestData.Read("items/products.yml", "items/products.schema.yml");
        document["Items"]![0]!["RequiredComponents"] = new JArray(
            new JObject { ["ItemId"] = "copper", ["Quantity"] = 1 });
        AssertSchemaAndParser(document, "products", false);
    }

    [TestCase(0)]
    [TestCase(-1)]
    [TestCase(int.MinValue)]
    public void AmmunitionConstructorRequiresPositiveCapacity(int capacity)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AmmunitionSupplyDefinition(capacity, 1500));
    }

    [TestCase(0d)]
    [TestCase(-1d)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void SupplyConstructorsRequirePositiveFiniteAmounts(double amount)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AmmunitionSupplyDefinition(60, amount));
        Assert.Throws<ArgumentOutOfRangeException>(() => new EnergySupplyDefinition(amount));
    }

    [Test]
    public void SupplyConstructorsRetainTypedConfiguration()
    {
        var ammunition = new AmmunitionSupplyDefinition(60, 1500);
        var energy = new EnergySupplyDefinition(4);
        Assert.That(ammunition.AmmoCapacity, Is.EqualTo(60));
        Assert.That(ammunition.ReloadDurationMs, Is.EqualTo(1500));
        Assert.That(energy.EnergyPerShot, Is.EqualTo(4));
    }

    [TestCase("ArmorFlat", "-1")]
    [TestCase("EnergyConsumption", "-1")]
    [TestCase("EnergyProductionFraction", "-0.1")]
    [TestCase("HeavyWeaponUpgrade", "1")]
    [TestCase("WeaponSlots", "3")]
    [TestCase("ToolSlots", "1")]
    [TestCase("CanStack", "true")]
    [TestCase("StackLimit", "2")]
    [TestCase("Abilities", "['cloak','cloak']")]
    [TestCase("RuntimeSlots", "{'Count':4,'CategoryId':'psionic_runtime'}")]
    [TestCase("RuntimeSlots", "{'Count':0,'CategoryId':'psionic_runtime'}")]
    [TestCase("RuntimeSlots", "{'Count':3,'CategoryId':'drone'}")]
    public void InvalidHightechValuesAreRejectedByBothSchemasAndParser(string field, string json)
    {
        var document = Read("hightech_slot");
        document["Items"]![0]![field] = JToken.Parse(json);
        AssertRejected(document, "hightech_slot");
    }

    [TestCase("psionic_runtime")]
    [TestCase("consumable")]
    public void SingleSkillItemsRequireOneEntryWithAPositiveCooldown(string file)
    {
        var document = Read(file);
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
    }

    [Test]
    public void FreeConsumablesAreValidButRuntimesRequireEnergy()
    {
        foreach (var file in new[] { "psionic_runtime", "consumable" })
        {
            var document = Read(file);
            var entry = document["Items"]![0]!["Abilities"]![0]!;
            entry["Costs"] = new JArray();
            AssertSchemaAndParser(document, file, file == "consumable");
            entry["Costs"] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = -1 });
            AssertRejected(document, file);
            entry["Costs"] = new JArray(new JObject { ["StatId"] = "health", ["Amount"] = 1 });
            AssertRejected(document, file);
        }
    }

    [Test]
    public void BlastWeaponsRequireAnExplicitAreaSelectionEvenWhenEmpty()
    {
        var document = Read("medium_weapon");
        var row = GameplayTestData.Find((JArray)document["Items"]!, "rocket_launcher_mk1");
        document["Items"] = new JArray(row);
        row = (JObject)document["Items"]![0]!;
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

    [TestCase("light_weapon", "Targets", "[]")]
    [TestCase("light_weapon", "Targets", "['Enemy', 'Enemy']")]
    [TestCase("light_weapon", "AffectedTargets", "['Enemy']")]
    [TestCase("consumable", "Targets", "['Hostile']")]
    [TestCase("consumable", "Targets", "[]")]
    [TestCase("repairing_laser", "Targets", "'Allied'")]
    [TestCase("mining_laser", "Targets", "['Neutral', 'Enemy']")]
    public void BothSchemasAndParserRejectInvalidTargetLists(string category, string field, string json)
    {
        var document = Read(category);
        document["Items"]![0]![field] = JToken.Parse(json);
        AssertRejected(document, category);
    }

    [Test]
    public void DronesRequireTargetsAndKitsCannotOverrideSelf()
    {
        var document = Read("consumable");
        var drone = GameplayTestData.Find((JArray)document["Items"]!, "repair_drone");
        var kit = GameplayTestData.Find((JArray)document["Items"]!, "weapon_kit");
        drone.Remove("Targets");
        AssertRejected(document, "consumable");
        drone["Targets"] = new JArray("Allied");
        drone["Abilities"]![0]!["AbilityId"] = "delayedExplosion";
        drone["AffectedTargets"] = new JArray();
        var definitions = AssertAccepted(document, "consumable");
        var item = (ConsumableItemDefinition)definitions["repair_drone"];
        Assert.That(item.Targets, Is.EqualTo(TargetCategories.Allied));
        Assert.That(item.AffectedTargets, Is.EqualTo(TargetCategories.None));
        Assert.That(((ConsumableItemDefinition)definitions["disrupter_drone"]).AffectedTargets, Is.Null);
        Assert.That(((ConsumableItemDefinition)definitions["weapon_kit"]).Targets, Is.EqualTo(TargetCategories.Self));
        kit["Targets"] = new JArray("Self");
        AssertRejected(document, "consumable");
        kit.Remove("Targets");
        kit["AffectedTargets"] = new JArray();
        AssertRejected(document, "consumable");
    }

    [Test]
    public void IntegralNumericTokensAgreeBetweenSchemasAndParser()
    {
        var weaponDocument = WeaponDocument();
        weaponDocument["Items"]![0]!["Supply"]!["AmmoCapacity"] = 60d;
        var weapon = (WeaponItemDefinition)AssertAccepted(weaponDocument, "light_weapon")["vulcan_mk1"];
        Assert.That(((AmmunitionSupplyDefinition)weapon.Supply).AmmoCapacity, Is.EqualTo(60));

        var fixtureDocument = GameplayTestData.Read("items/tool_fixture.yml", "items/tool_fixture.schema.yml");
        fixtureDocument["Items"]![0]!["ToolSlots"] = 9d;
        var fixtures = AssertAccepted(fixtureDocument, "tool_fixture");
        var fixtureId = (string)fixtureDocument["Items"]![0]!["Id"]!;
        Assert.That(((ToolFixtureItemDefinition)fixtures[fixtureId]).ToolSlots, Is.EqualTo(9));

        var resourceDocument = GameplayTestData.Read("items/resources.yml", "items/resources.schema.yml");
        var resource = (JObject)resourceDocument["Items"]![0]!;
        resource.Remove("CanStack");
        resource["StackLimit"] = 2d;
        var resources = AssertAccepted(resourceDocument, "resources");
        Assert.That(resources[(string)resource["Id"]!].StackLimit, Is.EqualTo(2));
    }

    [Test]
    public void AmmunitionCapacityBeyondRuntimeIntegerRangeIsRejected()
    {
        var document = WeaponDocument();
        document["Items"]![0]!["Supply"]!["AmmoCapacity"] = (long)int.MaxValue + 1;
        AssertSchemaAndParser(document, "light_weapon", false);
    }

    [Test]
    public void CompleteCatalogueUsesTypedDefinitionsAndPreservesExistingWeapons()
    {
        var document = GameplayTestData.ReadItems();
        AssertSchema(document, "items/item_schema.yml", true);
        var definitions = Parse(document);
        foreach (var (id, category) in new[]
        {
            ("vulcan_mk1", "light_weapon"), ("laser_mk1", "light_weapon"),
            ("plasma_mk1", "medium_weapon"), ("plasma_mk2", "medium_weapon"),
            ("hercules_mk1", "heavy_weapon"), ("hercules_mk2", "heavy_weapon")
        })
        {
            Assert.That(definitions[id], Is.TypeOf<WeaponItemDefinition>(), id);
            Assert.That(definitions[id].CategoryId, Is.EqualTo(category));
        }

        foreach (var definition in definitions.Values)
        {
            Assert.That(definition.GetType(), Is.Not.EqualTo(typeof(ItemDefinition)), definition.Id);
            Assert.That(definition.Mass, Is.GreaterThanOrEqualTo(0), definition.Id);
            Assert.That(double.IsFinite(definition.Mass), Is.True, definition.Id);
            AssertNoDictionaryProperties(definition.GetType());
            if (definition is WeaponItemDefinition weapon)
            {
                Assert.That(weapon.Supply, Is.InstanceOf<WeaponSupplyDefinition>(), definition.Id);
                AssertNoDictionaryProperties(weapon.Supply.GetType());
            }
        }

        var vulcan = (WeaponItemDefinition)definitions["vulcan_mk1"];
        var laser = (WeaponItemDefinition)definitions["laser_mk1"];
        Assert.That(vulcan.Supply, Is.EqualTo(new AmmunitionSupplyDefinition(60, 1500)));
        Assert.That(laser.Supply, Is.EqualTo(new EnergySupplyDefinition(2)));
        Assert.That(vulcan.Damage, Is.EqualTo(2.8));
        Assert.That(vulcan.SpreadDegrees, Is.EqualTo(6));
        Assert.That(laser.Damage, Is.EqualTo(6));
        Assert.That(laser.SpreadDegrees, Is.Zero);
        var row = GameplayTestData.Find((JArray)document["Items"]!, "vulcan_mk1");
        row["Damage"] = 500;
        row["Supply"]!["AmmoCapacity"] = 100;
        Assert.That(vulcan.Damage, Is.EqualTo(2.8));
        Assert.That(((AmmunitionSupplyDefinition)vulcan.Supply).AmmoCapacity, Is.EqualTo(60));
    }

    [TestCase("Ammunition", true, false, true, true)]
    [TestCase("Ammunition", false, false, true, false)]
    [TestCase("Ammunition", true, true, true, false)]
    [TestCase("Ammunition", true, false, false, false)]
    [TestCase("Energy", false, true, false, true)]
    [TestCase("Energy", true, true, false, false)]
    [TestCase("Energy", false, false, false, false)]
    [TestCase("Energy", false, true, true, false)]
    [TestCase("Hybrid", true, true, true, false)]
    public void SupplyAllowsExactlyTheSelectedShape(string mode, bool ammo, bool energy, bool reload, bool valid)
    {
        foreach (var category in new[] { "light_weapon", "medium_weapon", "heavy_weapon" })
        {
            var document = WeaponDocument(category);
            var supply = new JObject { ["Mode"] = mode };
            if (ammo) supply["AmmoCapacity"] = 60;
            if (energy) supply["EnergyPerShot"] = 4;
            if (reload) supply["ReloadDuration"] = 1500;
            document["Items"]![0]!["Supply"] = supply;
            AssertSchemaAndParser(document, category, valid);
        }
    }

    [TestCase("missing")]
    [TestCase("null")]
    [TestCase("scalar")]
    [TestCase("mode_missing")]
    [TestCase("mode_null")]
    [TestCase("mode_unknown")]
    [TestCase("capacity_null")]
    [TestCase("capacity_fractional")]
    [TestCase("capacity_zero")]
    [TestCase("capacity_negative")]
    [TestCase("capacity_string")]
    [TestCase("reload_zero")]
    [TestCase("reload_negative")]
    [TestCase("reload_null")]
    [TestCase("energy_zero")]
    [TestCase("energy_negative")]
    [TestCase("energy_null")]
    [TestCase("foreign_zero")]
    [TestCase("foreign_null")]
    [TestCase("unknown_field")]
    public void InvalidSupplyCannotEnterDefinitions(string mutation)
    {
        var document = WeaponDocument();
        var row = (JObject)document["Items"]![0]!;
        var supply = (JObject)row["Supply"]!;
        switch (mutation)
        {
            case "missing": row.Remove("Supply"); break;
            case "null": row["Supply"] = null; break;
            case "scalar": row["Supply"] = "Ammunition"; break;
            case "mode_missing": supply.Remove("Mode"); break;
            case "mode_null": supply["Mode"] = null; break;
            case "mode_unknown": supply["Mode"] = "ammunition"; break;
            case "capacity_null": supply["AmmoCapacity"] = null; break;
            case "capacity_fractional": supply["AmmoCapacity"] = 2.5; break;
            case "capacity_zero": supply["AmmoCapacity"] = 0; break;
            case "capacity_negative": supply["AmmoCapacity"] = -1; break;
            case "capacity_string": supply["AmmoCapacity"] = "60"; break;
            case "reload_zero": supply["ReloadDuration"] = 0; break;
            case "reload_negative": supply["ReloadDuration"] = -1; break;
            case "reload_null": supply["ReloadDuration"] = null; break;
            case "energy_zero": row["Supply"] = new JObject { ["Mode"] = "Energy", ["EnergyPerShot"] = 0 }; break;
            case "energy_negative": row["Supply"] = new JObject { ["Mode"] = "Energy", ["EnergyPerShot"] = -1 }; break;
            case "energy_null": row["Supply"] = new JObject { ["Mode"] = "Energy", ["EnergyPerShot"] = null }; break;
            case "foreign_zero": supply["EnergyPerShot"] = 0; break;
            case "foreign_null": supply["EnergyPerShot"] = null; break;
            case "unknown_field": supply["Cost"] = 1; break;
        }
        AssertSchemaAndParser(document, "light_weapon", false);
    }

    [TestCase("HitScan", "Ammunition")]
    [TestCase("HitScan", "Energy")]
    [TestCase("Projectile", "Ammunition")]
    [TestCase("Projectile", "Energy")]
    public void DeliveryAndSupplyAreIndependent(string delivery, string mode)
    {
        var document = WeaponDocument();
        var row = document["Items"]![0]!;
        row["DeliveryType"] = delivery;
        if (delivery == "Projectile")
        {
            ((JObject)row).Remove("Range");
            row["ProjectileId"] = "heavy_canon_standard";
            row["PresentationId"] = "heavy_canon_standard";
        }
        if (mode == "Energy") row["Supply"] = new JObject { ["Mode"] = mode, ["EnergyPerShot"] = 4 };
        var definition = (WeaponItemDefinition)AssertAccepted(document, "light_weapon")["vulcan_mk1"];
        Assert.That(definition.DeliveryType.ToString(), Is.EqualTo(delivery));
        Assert.That(definition.Supply.GetType(), Is.EqualTo(mode == "Energy" ? typeof(EnergySupplyDefinition) : typeof(AmmunitionSupplyDefinition)));
    }

    [TestCase("light_weapon")]
    [TestCase("medium_weapon")]
    [TestCase("heavy_weapon")]
    public void ProjectileDeliveryRequiresAProjectileAndHitscanRequiresRange(string category)
    {
        var document = WeaponDocument(category);
        var row = (JObject)document["Items"]![0]!;
        row["ProjectileId"] = "heavy_canon_standard";
        AssertSchemaAndParser(document, category, false);
        row["DeliveryType"] = "Projectile";
        row["PresentationId"] = "heavy_canon_standard";
        AssertSchemaAndParser(document, category, false);
        row.Remove("Range");
        AssertSchemaAndParser(document, category, true);
        row.Remove("ProjectileId");
        AssertSchemaAndParser(document, category, false);
        row["ProjectileId"] = "missing";
        Assert.That(() => Parse(document), Throws.InstanceOf<ArgumentException>().With.Message.Contains("ProjectileId"));
    }

    [Test]
    public void ProjectileDamageHasExactlyOneOwnerAtEveryWeaponSize()
    {
        foreach (var category in new[] { "light_weapon", "medium_weapon", "heavy_weapon" })
        {
            var document = WeaponDocument(category);
            var row = (JObject)document["Items"]![0]!;
            row["DeliveryType"] = "Projectile";
            row.Remove("Range");
            row["ProjectileId"] = "standard_rocket";
            row["Targets"] = new JArray("Allied", "Enemy");
            row["AffectedTargets"] = new JArray("Self", "Neutral");
            row["PresentationId"] = "rocket_standard";
            row["Damage"] = 142.5;
            row["DamageSource"] = "physical";
            var item = (WeaponItemDefinition)AssertAccepted(document, category)["vulcan_mk1"];
            Assert.That(item.Targets, Is.EqualTo(TargetCategories.Allied | TargetCategories.Enemy));
            Assert.That(item.AffectedTargets, Is.EqualTo(TargetCategories.Self | TargetCategories.Neutral));
            Assert.That(item.DamageSource, Is.EqualTo("physical"));
            Assert.That(item.Damage, Is.EqualTo(142.5));
            row.Remove("Damage");
            AssertRejected(document, category);
            row["Damage"] = 120;
            row.Remove("DamageSource");
            AssertRejected(document, category);
        }
    }

    [Test]
    public void PlasmaTiersScaleDamageAndCadenceWithTheSameEnergySupply()
    {
        var data = GameplayTestData.Load();
        for (var tier = 1; tier <= 5; tier++)
        {
            var item = (WeaponItemDefinition)data.Items.GetById("plasma_mk" + tier);
            Assert.That(item.DisplayName, Is.EqualTo("Plasma Mk" + tier));
            Assert.That(item.Tier, Is.EqualTo(tier));
            Assert.That(item.CategoryId, Is.EqualTo("medium_weapon"));
            Assert.That(item.Archetype, Is.EqualTo("Plasma"));
            Assert.That(item.DeliveryType, Is.EqualTo(WeaponDeliveryType.HitScan));
            Assert.That(item.Projectile, Is.Null);
            Assert.That(item.Presentation.Id, Is.EqualTo("plasma_standard"));
            Assert.That(item.DamageSource, Is.EqualTo("plasma"));
            Assert.That(item.Damage, Is.EqualTo(15 + (tier - 1) * 4));
            Assert.That(item.AttackSpeed, Is.EqualTo(3 + tier));
            Assert.That(item.ShieldDamageMultiplier, Is.EqualTo(1.25));
            Assert.That(item.HullDamageMultiplier, Is.EqualTo(.75));
            Assert.That(item.ArmorPenetrationPercent, Is.Zero);
            Assert.That(item.Range, Is.EqualTo(800));
            Assert.That(item.Mass, Is.EqualTo(5));
            Assert.That(item.EnergyConsumption, Is.EqualTo(5));
            Assert.That(item.Supply, Is.EqualTo(new EnergySupplyDefinition(5)));
        }
    }

    [Test]
    public void HerculesTiersShareFlightAndDefensesButScaleRawDamage()
    {
        var data = GameplayTestData.Load();
        var projectile = data.Projectiles.GetById("heavy_canon_standard");
        Assert.That(projectile.Flight.Speed, Is.EqualTo(800));
        for (var tier = 1; tier <= 5; tier++)
        {
            var item = (WeaponItemDefinition)data.Items.GetById("hercules_mk" + tier);
            Assert.That(item.Tier, Is.EqualTo(tier));
            Assert.That(item.Mass, Is.EqualTo(7));
            Assert.That(item.Projectile, Is.SameAs(projectile));
            Assert.That(item.Presentation.Id, Is.EqualTo("heavy_canon_standard"));
            Assert.That(item.DeliveryType, Is.EqualTo(WeaponDeliveryType.Projectile));
            Assert.That(item.Damage, Is.EqualTo(300 + tier * 50));
            Assert.That(item.ShieldDamageMultiplier, Is.EqualTo(.8));
            Assert.That(item.ArmorPenetrationPercent, Is.EqualTo(15));
            Assert.That(item.Range, Is.EqualTo(double.PositiveInfinity));
            Assert.That(item.AttackSpeed, Is.EqualTo(1));
            Assert.That(item.Supply, Is.EqualTo(new AmmunitionSupplyDefinition(1, 500)));
        }
        var vulcan = (WeaponItemDefinition)data.Items.GetById("vulcan_mk1");
        Assert.That(vulcan.Projectile, Is.Null);
        Assert.That(vulcan.ShieldDamageMultiplier, Is.EqualTo(1));
        Assert.That(vulcan.ArmorPenetrationPercent, Is.Zero);
    }

    [TestCase("Archetype")]
    [TestCase("Targets")]
    [TestCase("DeliveryType")]
    [TestCase("PresentationId")]
    [TestCase("DamageSource")]
    [TestCase("Damage")]
    [TestCase("AttackSpeed")]
    [TestCase("Range")]
    [TestCase("EnergyConsumption")]
    public void RequiredWeaponFieldsCannotBeOmitted(string field)
    {
        var document = WeaponDocument();
        ((JObject)document["Items"]![0]!).Remove(field);
        AssertSchemaAndParser(document, "light_weapon", false);
    }

    [TestCase("Values")]
    [TestCase("Weapon")]
    [TestCase("SupplyMode")]
    [TestCase("AmmoCapacity")]
    [TestCase("EnergyPerShot")]
    [TestCase("MagazinSize")]
    [TestCase("MagazineCapacity")]
    public void LegacyAndMisplacedFieldsAreRejectedEvenWithCurrentVersion(string field)
    {
        var document = WeaponDocument();
        document["Items"]![0]![field] = field is "Values" or "Weapon" ? new JObject() : new JValue(1);
        AssertSchemaAndParser(document, "light_weapon", false);
    }

    [Test]
    public void CategoryValueListsAndOldDocumentVersionsAreRejected()
    {
        var categories = GameplayTestData.Read("items/item_category_definitions.yml", "items/item_category_schema.yml");
        categories["Categories"]![0]!["Values"] = "Mass,Speed";
        AssertSchema(categories, "items/item_category_schema.yml", false);
        Assert.Catch<ArgumentException>(() => ItemTestData.ParseCategories(categories, _ => null!));
        var document = WeaponDocument();
        document["Version"] = "2.0.0";
        AssertSchemaAndParser(document, "light_weapon", false);
    }

    [Test]
    public void OmittedSpreadDefaultsToZeroAndExplicitSpreadIsValidated()
    {
        var document = WeaponDocument();
        var row = (JObject)document["Items"]![0]!;
        row.Remove("SpreadDegrees");
        var definitions = AssertAccepted(document, "light_weapon");
        Assert.That(((WeaponItemDefinition)definitions["vulcan_mk1"]).SpreadDegrees, Is.Zero);
        foreach (var value in new[] { -1d, 181d })
        {
            row["SpreadDegrees"] = value;
            AssertSchemaAndParser(document, "light_weapon", false);
        }
        row["SpreadDegrees"] = null;
        AssertSchemaAndParser(document, "light_weapon", false);
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void ParserRejectsNonfiniteNumbers(double value)
    {
        foreach (var field in new[] { "Mass", "Damage", "AttackSpeed", "Range", "SpreadDegrees", "EnergyConsumption" })
        {
            var document = WeaponDocument();
            document["Items"]![0]![field] = value;
            Assert.Catch<ArgumentException>(() => Parse(document), field);
        }
        foreach (var mode in new[] { "Ammunition", "Energy" })
        {
            var document = WeaponDocument();
            document["Items"]![0]!["Supply"] = mode == "Energy"
                ? new JObject { ["Mode"] = mode, ["EnergyPerShot"] = value }
                : new JObject { ["Mode"] = mode, ["AmmoCapacity"] = 60, ["ReloadDuration"] = value };
            Assert.Catch<ArgumentException>(() => Parse(document), mode);
        }
    }

    [Test]
    public void SensorDefinitionsRetainTheirTypedConfiguration()
    {
        var items = GameplayTestData.Load().Items;
        var basic = (RadarScannerItemDefinition)items.GetById("basic_radar_scanner");
        var advanced = (RadarScannerItemDefinition)items.GetById("advanced_radar_scanner");
        Assert.That(basic.Range, Is.EqualTo(1500));
        Assert.That(advanced.Range, Is.EqualTo(2500));
        Assert.That(basic.EnergyConsumption, Is.EqualTo(50));
        Assert.That(advanced.EnergyConsumption, Is.EqualTo(50));
        foreach (var item in new ItemDefinition[] { basic, advanced })
        {
            Assert.That(item.Mass, Is.EqualTo(20));
            Assert.That(item.CanStack, Is.False);
            Assert.That(item.StackLimit, Is.EqualTo(1));
        }
    }

    [TestCase("radar_scanner", "Range")]
    [TestCase("radar_scanner", "EnergyConsumption")]
    public void SensorFieldsRequireFiniteNonnegativeNumbers(string category, string field)
    {
        foreach (var mutation in new[] { "missing", "null", "negative", "string" })
        {
            var document = GameplayTestData.Read($"items/{category}.yml", $"items/{category}.schema.yml");
            var row = (JObject)document["Items"]![0]!;
            if (mutation == "missing") row.Remove(field);
            else if (mutation == "null") row[field] = null;
            else if (mutation == "negative") row[field] = -1;
            else row[field] = "25";
            AssertSchemaAndParser(document, category, false);
        }
        foreach (var value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            var document = GameplayTestData.Read($"items/{category}.yml", $"items/{category}.schema.yml");
            document["Items"]![0]![field] = value;
            Assert.Catch<ArgumentException>(() => Parse(document));
        }
        var valid = GameplayTestData.Read($"items/{category}.yml", $"items/{category}.schema.yml");
        valid["Items"]![0]![field] = 0;
        AssertSchemaAndParser(valid, category, true);
    }

    [TestCase("radar_scanner", "EnergyStorage")]
    [TestCase("radar_scanner", "Radius")]
    public void SensorDefinitionsRejectFieldsFromOtherCategories(string category, string field)
    {
        var document = GameplayTestData.Read($"items/{category}.yml", $"items/{category}.schema.yml");
        document["Items"]![0]![field] = 100;
        AssertSchemaAndParser(document, category, false);
    }

    private static JObject WeaponDocument(string category = "light_weapon")
    {
        var document = GameplayTestData.Read("items/light_weapon.yml", "items/light_weapon.schema.yml");
        var weapon = GameplayTestData.Find((JArray)document["Items"]!, "vulcan_mk1");
        weapon["CategoryId"] = category;
        document["Items"] = new JArray(weapon);
        return document;
    }

    private static void AssertNoDictionaryProperties(Type type)
    {
        Assert.That(type.GetProperty("Values"), Is.Null);
        foreach (var property in type.GetProperties())
        {
            var propertyType = property.PropertyType;
            Assert.That(typeof(IDictionary).IsAssignableFrom(propertyType), Is.False, $"{type.Name}.{property.Name}");
            Assert.That(typeof(JToken).IsAssignableFrom(propertyType), Is.False, $"{type.Name}.{property.Name}");
            if (!propertyType.IsGenericType) continue;
            var definition = propertyType.GetGenericTypeDefinition();
            Assert.That(definition, Is.Not.EqualTo(typeof(IReadOnlyDictionary<,>)).And.Not.EqualTo(typeof(IDictionary<,>)), $"{type.Name}.{property.Name}");
        }
    }
}
