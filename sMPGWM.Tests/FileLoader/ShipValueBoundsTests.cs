using sMPGWM.Scripts.GameplayDataSystem;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class ShipValueBoundsTests
{
    [Test]
    public void MassCannotExceedRuntimeMassLimit()
    {
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        document["ships"]![0]!["mass"] = (double)float.MaxValue;
        AssertSchema(document, false);
        Assert.Catch<ArgumentException>(() => GameplayCatalogueLoader.LoadShips(_ => document, _ => true));
        document["ships"]![0]!["mass"] = (double)(float.MaxValue / 2);
        AssertSchema(document, true);
        Assert.DoesNotThrow(() => GameplayCatalogueLoader.LoadShips(_ => document, _ => true));
    }

    [TestCase(1e100)]
    [TestCase(-1e100)]
    public void ColliderCoordinatesMustFitGodotVectors(double coordinate)
    {
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        document["ships"]![0]!["collider_points"]![0]![0] = coordinate;
        AssertSchema(document, false);
    }

    [TestCase("ShieldCapacity")]
    [TestCase("Speed")]
    [TestCase("AfterBurnerSpeed")]
    [TestCase("RotationSpeed")]
    [TestCase("Acceleration")]
    [TestCase("AfterBurnerAcceleration")]
    [TestCase("Armor")]
    [TestCase("RechargeTime")]
    [TestCase("DownTime")]
    [TestCase("EnergyProduction")]
    [TestCase("EnergyStorage")]
    public void EveryModifierRejectsNonFiniteAndOutOfRangeValues(string field)
    {
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        var modifiers = document["ships"]![0]!["stat_modifiers"]!;
        foreach (var value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e100, -1e100 })
        {
            modifiers[field] = value;
            var error = Assert.Catch<ArgumentException>(() => GameplayCatalogueLoader.LoadShips(_ => document, _ => true));
            Assert.That(error!.Message, Does.Contain(field));
        }
        foreach (var value in new[] { -(double)float.MaxValue, (double)float.MaxValue })
        {
            modifiers[field] = value;
            Assert.DoesNotThrow(() => GameplayCatalogueLoader.LoadShips(_ => document, _ => true));
        }
    }

    private static void AssertSchema(JObject document, bool valid)
    {
        var result = YamlParser.ValidateAndReturn(document.ToString(),
            File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "ship_schema.yml")), "test", "ship_schema.yml");
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        Assert.That(result.IsSuccess, Is.EqualTo(valid), result.Error?.ToDisplayString());
    }
}
