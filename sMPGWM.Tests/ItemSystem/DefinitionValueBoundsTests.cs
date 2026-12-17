using Newtonsoft.Json.Linq;
using static sMPGWM.Tests.ItemSystem.ItemSchemaTestData;

namespace sMPGWM.Tests.ItemSystem;

public sealed class DefinitionValueBoundsTests
{
    [TestCase("Speed")]
    [TestCase("AfterBurnerSpeed")]
    [TestCase("RotationSpeed")]
    [TestCase("Acceleration")]
    [TestCase("AfterBurnerAcceleration")]
    public void MovementMustFitRuntimeFloatBeforeEquipmentCreation(string field)
    {
        var document = Read("engine");
        document["Items"]![0]![field] = 1e100;
        AssertRejected(document, "engine");
        document["Items"]![0]![field] = (double)float.MaxValue;
        AssertAccepted(document, "engine");
    }

    [TestCaseSource(typeof(ItemSchemaTestData), nameof(Categories))]
    public void EveryCategoryRequiresExplicitNonnegativeMass(string category)
    {
        foreach (var mutation in new[] { "missing", "null", "negative", "string" })
        {
            var document = Read(category);
            var row = (JObject)document["Items"]![0]!;
            if (mutation == "missing") row.Remove("Mass");
            else if (mutation == "null") row["Mass"] = null;
            else if (mutation == "negative") row["Mass"] = -1;
            else row["Mass"] = "1";
            AssertRejected(document, category);
        }
    }

    [TestCaseSource(typeof(ItemSchemaTestData), nameof(Categories))]
    public void MassCannotExceedRuntimeMassLimit(string category)
    {
        var document = Read(category);
        document["Items"]![0]!["Mass"] = (double)float.MaxValue;
        AssertRejected(document, category);
        document["Items"]![0]!["Mass"] = (double)(float.MaxValue / 2);
        AssertAccepted(document, category);
    }

    [Test]
    public void ShieldDowntimeMustFitRuntimeTickConversion()
    {
        var document = Read("shield_generator");
        document["Items"]![0]!["DownTime"] = 1e100;
        AssertRejected(document, "shield_generator");
        document["Items"]![0]!["DownTime"] = long.MaxValue / 60d;
        AssertAccepted(document, "shield_generator");
    }

    [TestCaseSource(typeof(ItemSchemaTestData), nameof(Categories))]
    public void GameplayReferencesRespectProtocolIdentifierLimit(string category)
    {
        var document = Read(category);
        if (category is not ("products" or "materials" or "resources"))
        {
            var entry = new JObject
            {
                ["AbilityId"] = new string('a', 65), ["CooldownMs"] = 1000,
                ["Costs"] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = 1 })
            };
            document["Items"]![0]!["Abilities"] = new JArray(entry);
            AssertRejected(document, category);
            entry["AbilityId"] = new string('a', 64);
            AssertAccepted(document, category);
        }
        document["Items"]![0]!["BehaviourGrants"] = new JArray(new JObject
        {
            ["BehaviourId"] = new string('b', 65), ["While"] = "Equipped", ["Lifetime"] = "WhileSourceActive"
        });
        AssertRejected(document, category);
        document["Items"]![0]!["BehaviourGrants"]![0]!["BehaviourId"] = new string('b', 64);
        AssertAccepted(document, category);
    }

    [TestCase("ReloadDuration")]
    [TestCase("EnergyPerShot")]
    public void WeaponSupplySchemasRejectNumericOverflow(string field)
    {
        foreach (var category in new[] { "light_weapon", "medium_weapon", "heavy_weapon" })
        {
            var document = Read(category);
            document["Items"]![0]!["Supply"] = field == "ReloadDuration"
                ? new JObject { ["Mode"] = "Ammunition", ["AmmoCapacity"] = 10, [field] = double.MaxValue }
                : new JObject { ["Mode"] = "Energy", [field] = double.MaxValue };
            AssertAccepted(document, category);
            var yaml = document.ToString().Replace(double.MaxValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture), "1e999", StringComparison.Ordinal);
            foreach (var schema in new[] { $"items/{category}.schema.yml", "items/item_schema.yml" })
                AssertSchemaText(yaml, schema, false);
        }
    }
}
