using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class ShipValueBoundsTests
{
    [Test]
    public void MassCannotExceedRuntimeMassLimit()
    {
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        document["Ships"]![0]!["Mass"] = (double)float.MaxValue;
        AssertSchema(document, false);
        Assert.Catch<ArgumentException>(() => GameplayTestData.LoadShips(document));
        document["Ships"]![0]!["Mass"] = (double)(float.MaxValue / 2);
        AssertSchema(document, true);
        Assert.DoesNotThrow(() => GameplayTestData.LoadShips(document));
    }

    [TestCase(1e100)]
    [TestCase(-1e100)]
    public void ColliderCoordinatesMustFitGodotVectors(double coordinate)
    {
        var document = GameplayTestData.Read("ship_presentations.yml", "ship_presentations.schema.yml");
        document["ShipPresentations"]![0]!["ColliderPoints"]![0]![0] = coordinate;
        AssertSchema(document, false, "ship_presentations.schema.yml");
        Assert.Catch<ArgumentException>(() => GameplayTestData.LoadShips(presentations: document));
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
        var modifiers = document["Ships"]![0]!["StatModifiers"]!;
        foreach (var value in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, 1e100, -1e100 })
        {
            modifiers[field] = value;
            var error = Assert.Catch<ArgumentException>(() => GameplayTestData.LoadShips(document));
            Assert.That(error!.Message, Does.Contain(field));
        }
        foreach (var value in new[] { -(double)float.MaxValue, (double)float.MaxValue })
        {
            modifiers[field] = value;
            Assert.DoesNotThrow(() => GameplayTestData.LoadShips(document));
        }
    }

    private static void AssertSchema(JObject document, bool valid, string schema = "ship_schema.yml")
    {
        var result = YamlParser.ValidateAndReturn(document.ToString(),
            File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", schema)), "test", schema);
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        Assert.That(result.IsSuccess, Is.EqualTo(valid), result.Error?.ToDisplayString());
    }
}
