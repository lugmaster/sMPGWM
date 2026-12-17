using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using static sMPGWM.Tests.FileLoader.SchemaAssertions;

namespace sMPGWM.Tests.FileLoader;

public class ShipDefinitionTests
{
    [Test]
    public void PackagedFighterPreservesConfiguration()
    {
        var ship = GameplayTestData.LoadShips().GetById("fighter");
        Assert.Multiple(() =>
        {
            Assert.That(ship.Name, Is.EqualTo("fighter"));
            Assert.That(ship.Description, Is.EqualTo("An agile combat ship with bonuses to speed, acceleration, and handling."));
            Assert.That(ship.Presentation.Id, Is.EqualTo("fighter"));
            Assert.That(ship.Presentation.TexturePath, Is.EqualTo("res://assets/mocks/ship_fighter_reference.png"));
            Assert.That(ship.Presentation.ColliderPoints, Has.Count.EqualTo(20));
            Assert.That(ship.Presentation.ColliderPoints[0], Is.EqualTo(new Godot.Vector2(27, -1)));
            Assert.That(ship.Presentation.WeaponFixturePoints, Is.EqualTo(new[] { new Godot.Vector2(1, -15), new Godot.Vector2(1, 15) }));
            Assert.That(ship.Presentation.ToolFixturePoint, Is.EqualTo(new Godot.Vector2(15, 0)));
            Assert.That(ship.StatModifiers.Speed, Is.EqualTo(50));
            Assert.That(ship.StatModifiers.AfterBurnerSpeed, Is.EqualTo(50));
            Assert.That(ship.StatModifiers.RotationSpeed, Is.EqualTo(2));
            Assert.That(ship.StatModifiers.Acceleration, Is.EqualTo(0.1));
            Assert.That(ship.StatModifiers.AfterBurnerAcceleration, Is.EqualTo(0.1));
            Assert.That(ship.Health, Is.EqualTo(150));
            Assert.That(ship.Mass, Is.EqualTo(200));
        });
    }

    [TestCase("Description", null)]
    [TestCase("ColliderType", "'generated'")]
    [TestCase("Health", "0")]
    [TestCase("StatModifiers", "{'Unknown':350}")]
    public void SchemaAndLoaderRejectInvalidShipFields(string field, string? json)
    {
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        var ship = (JObject)document["Ships"]![0]!;
        if (json == null) ship.Remove(field);
        else ship[field] = JToken.Parse(json);
        AssertSchema(document, "ship_schema.yml", false);
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.LoadShips(document));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.ShipSource));
        Assert.That(error.Message, Does.Contain(field));
    }

    [Test]
    public void UnknownPresentationNamesIdentifyTheShipCatalogue()
    {
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        document["Ships"]![0]!["PresentationId"] = "missing_presentation";
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.LoadShips(document));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.ShipSource));
        Assert.That(error.Message, Does.Contain("PresentationId").And.Contain("missing_presentation"));
    }

    [Test]
    public void DuplicatePresentationIdsIdentifyTheirOwnCatalogue()
    {
        var document = GameplayTestData.Read("ship_presentations.yml", "ship_presentations.schema.yml");
        var rows = (JArray)document["ShipPresentations"]!;
        rows.Add(rows[0]!.DeepClone());
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.LoadShips(presentations: document));
        Assert.That(error!.Message, Does.Contain("ship_presentations.yml").And.Contain("fighter").And.Contain("duplicate"));
    }

    [TestCase(null)]
    [TestCase("[]")]
    [TestCase("[[1, 2, 3]]")]
    [TestCase("[[\"1\", 2]]")]
    [TestCase("[[1, 1e100]]")]
    public void SchemaRequiresAtLeastOneNumericCoordinatePair(string? points)
    {
        var document = GameplayTestData.Read("ship_presentations.yml", "ship_presentations.schema.yml");
        var presentation = (JObject)document["ShipPresentations"]![0]!;
        if (points == null) presentation.Remove("WeaponFixturePoints");
        else presentation["WeaponFixturePoints"] = JToken.Parse(points);

        var result = AssertSchema(document, "ship_presentations.schema.yml", false);
        Assert.That(result.Error!.Message, Does.Contain("WeaponFixturePoints"));
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.LoadShips(presentations: document));
        Assert.That(error!.Message, Does.Contain("WeaponFixturePoints"));
    }

    [Test]
    public void FixturePointsReachRuntimeInAuthoredOrder()
    {
        var document = GameplayTestData.Read("ship_presentations.yml", "ship_presentations.schema.yml");
        var coordinates = JArray.Parse("[[-1.5, 2.25], [0, 0], [3, -4]]");
        document["ShipPresentations"]![0]!["WeaponFixturePoints"] = coordinates;
        AssertSchema(document, "ship_presentations.schema.yml", true);
        var data = GameplayTestData.LoadShips(presentations: document).GetById("fighter");
        using var runtime = new ShipRuntime(data);
        Assert.That(runtime.WeaponFixturePoints, Has.Count.EqualTo(coordinates.Count));
        Assert.That(runtime.WeaponFixturePoints, Is.SameAs(data.Presentation.WeaponFixturePoints));
        for (var i = 0; i < coordinates.Count; i++)
            Assert.That(runtime.WeaponFixturePoints[i], Is.EqualTo(new Godot.Vector2((float)coordinates[i][0]!, (float)coordinates[i][1]!)));
    }

    [Test]
    public void MassCannotExceedRuntimeMassLimit()
    {
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        document["Ships"]![0]!["Mass"] = (double)float.MaxValue;
        AssertSchema(document, "ship_schema.yml", false);
        Assert.Catch<ArgumentException>(() => GameplayTestData.LoadShips(document));
        document["Ships"]![0]!["Mass"] = (double)(float.MaxValue / 2);
        AssertSchema(document, "ship_schema.yml", true);
        Assert.DoesNotThrow(() => GameplayTestData.LoadShips(document));
    }
}
