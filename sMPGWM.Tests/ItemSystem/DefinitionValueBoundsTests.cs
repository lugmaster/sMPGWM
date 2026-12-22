using Newtonsoft.Json.Linq;
using static sMPGWM.Tests.FileLoader.SchemaAssertions;
using static sMPGWM.Tests.ItemSystem.ItemSchemaTestData;

namespace sMPGWM.Tests.ItemSystem;

public sealed class DefinitionValueBoundsTests
{
    [TestCase("Speed")]
    [TestCase("Acceleration")]
    public void MovementMustFitRuntimeFloatBeforeEquipmentCreation(string field)
    {
        var document = OneItem("engine");
        document["Items"]![0]![field] = 1e100;
        AssertRejected(document, "engine");
        document["Items"]![0]![field] = (double)float.MaxValue;
        AssertAccepted(document, "engine");
    }

    [Test]
    public void AfterburnerConsumptionIsRequiredAndNonnegative()
    {
        var document = OneItem("engine");
        var item = (JObject)document["Items"]![0]!;
        item.Remove("AfterBurnerEnergyConsumption");
        AssertRejected(document, "engine");
        item["AfterBurnerEnergyConsumption"] = -1;
        AssertRejected(document, "engine");
        item["AfterBurnerEnergyConsumption"] = 0;
        AssertAccepted(document, "engine");
    }

    [Test]
    public void MassIsMandatoryAndBoundedByRuntimeCapacity()
    {
        var document = OneItem("engine");
        var item = (JObject)document["Items"]![0]!;
        item.Remove("Mass");
        AssertRejected(document, "engine");
        foreach (var invalid in new[] { -1d, (double)float.MaxValue })
        {
            item["Mass"] = invalid;
            AssertRejected(document, "engine");
        }
        item["Mass"] = (double)(float.MaxValue / 2);
        AssertAccepted(document, "engine");
    }

    [Test]
    public void ShieldDowntimeMustFitRuntimeTickConversion()
    {
        var document = OneItem("shield_generator");
        document["Items"]![0]!["DownTime"] = 1e100;
        AssertRejected(document, "shield_generator");
        document["Items"]![0]!["DownTime"] = long.MaxValue / 60d;
        AssertAccepted(document, "shield_generator");
    }

    [Test]
    public void GameplayReferencesRespectProtocolIdentifierLimit()
    {
        var document = OneItem("engine");
        var row = document["Items"]![0]!;
        var ability = new JObject
        {
            ["AbilityId"] = new string('a', 65), ["CooldownMs"] = 1000,
            ["Costs"] = new JArray(new JObject { ["StatId"] = "energy_storage", ["Amount"] = 1 })
        };
        row["Abilities"] = new JArray(ability);
        AssertRejected(document, "engine");
        ability["AbilityId"] = new string('a', 64);
        var grant = new JObject
        {
            ["BehaviourId"] = new string('b', 65), ["While"] = "Equipped", ["Lifetime"] = "WhileSourceActive"
        };
        row["BehaviourGrants"] = new JArray(grant);
        AssertRejected(document, "engine");
        grant["BehaviourId"] = new string('b', 64);
        AssertAccepted(document, "engine");
    }

    [TestCase("ReloadDuration")]
    [TestCase("EnergyPerShot")]
    public void WeaponSupplyRejectsNumericOverflow(string field)
    {
        var document = OneItem("light_weapon");
        document["Items"]![0]!["Supply"] = field == "ReloadDuration"
            ? new JObject { ["Mode"] = "Ammunition", ["AmmoCapacity"] = 10, [field] = double.MaxValue }
            : new JObject { ["Mode"] = "Energy", [field] = double.MaxValue };
        AssertAccepted(document, "light_weapon");
        var yaml = document.ToString().Replace(double.MaxValue.ToString("R", System.Globalization.CultureInfo.InvariantCulture), "1e999", StringComparison.Ordinal);
        AssertSchemaText(yaml, "items/light_weapon.schema.yml", false);
    }
}
