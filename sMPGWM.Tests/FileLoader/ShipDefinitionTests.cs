using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ShipSystem;
using static sMPGWM.Tests.FileLoader.SchemaAssertions;

namespace sMPGWM.Tests.FileLoader;

public class ShipDefinitionTests
{
    [Test]
    public void ThrustersUseOrderedInclusiveTexturePixels()
    {
        var ships = GameplayTestData.LoadShips();
        var fighter = ships.GetById(PlayerStartupData.Create().ShipId).Presentation;
        Assert.That(fighter.Thrusters, Has.Count.EqualTo(2));
        Assert.That(fighter.Thrusters[0], Is.EqualTo((new Godot.Vector2(8, 41), new Godot.Vector2(8, 57))));
        Assert.That(fighter.Thrusters[1], Is.EqualTo((new Godot.Vector2(8, 70), new Godot.Vector2(8, 86))));
        Assert.That(fighter.ReverseThrusters, Is.EqualTo(new[]
        {
            (new Godot.Vector2(72, 36), new Godot.Vector2(72, 42)),
            (new Godot.Vector2(72, 85), new Godot.Vector2(72, 91))
        }));
        Assert.That(fighter.NorthYawThrusters, Is.EqualTo(new[] { (new Godot.Vector2(58, 12), new Godot.Vector2(64, 12)) }));
        Assert.That(fighter.SouthYawThrusters, Is.EqualTo(new[] { (new Godot.Vector2(58, 115), new Godot.Vector2(64, 115)) }));
        Assert.That(fighter.NorthThrusters, Is.EqualTo(new[] { (new Godot.Vector2(38, 23), new Godot.Vector2(41, 23)) }));
        Assert.That(fighter.SouthThrusters, Is.EqualTo(new[] { (new Godot.Vector2(38, 104), new Godot.Vector2(41, 104)) }));
        Assert.That(ships.GetById("fighter").Presentation.Thrusters, Is.Empty);
        var alien = ships.GetById("alien_fighter").Presentation;
        Assert.That(alien.ReverseThrusters, Is.Empty);
        Assert.That(alien.NorthYawThrusters, Is.Empty);
        Assert.That(alien.SouthYawThrusters, Is.Empty);
        Assert.That(alien.NorthThrusters, Is.Empty);
        Assert.That(alien.SouthThrusters, Is.Empty);
        Assert.That(alien.Thrusters, Has.Count.EqualTo(2));
        Assert.That(alien.Thrusters[0], Is.EqualTo((new Godot.Vector2(8, 23), new Godot.Vector2(8, 31))));
        Assert.That(alien.Thrusters[1], Is.EqualTo((new Godot.Vector2(8, 32), new Godot.Vector2(8, 40))));
    }

    [TestCase("fighter_m", "EngineMode", null)]
    [TestCase("fighter_m", "EngineMode", "unknown")]
    [TestCase("fighter_m", "EngineIdleId", null)]
    [TestCase("fighter_m", "EngineAcceleratingId", null)]
    [TestCase("fighter_m", "EngineAfterburnerId", null)]
    [TestCase("alien_fighter", "EngineCruisingId", null)]
    [TestCase("alien_fighter", "EngineIdleId", "engine_c_low")]
    [TestCase("alien_fighter", "EngineAcceleratingId", "engine_c_high")]
    [TestCase("alien_fighter", "EngineAfterburnerId", "engine_c_max")]
    public void SchemaAndLoaderRejectInvalidEngineSettings(string id, string field, string? value)
    {
        var document = GameplayTestData.Read("ship_presentations.yml", "ship_presentations.schema.yml");
        var row = GameplayTestData.Find((JArray)document["ShipPresentations"]!, id);
        if (value == null) row.Remove(field);
        else row[field] = value;
        AssertSchema(document, "ship_presentations.schema.yml", false);
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.LoadShips(presentations: document));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.ShipPresentationSource));
        Assert.That(error.Message, Does.Contain(field));
    }

    [TestCase("[[[8,41]]]")]
    [TestCase("[[[8,41],[8,41]]]")]
    [TestCase("[[[-1,41],[8,57]]]")]
    [TestCase("[[[8,41],[8,57.5]]]")]
    public void ThrustersRequireTwoDistinctPixelsPerNozzle(string spans)
    {
        var document = GameplayTestData.Read("ship_presentations.yml", "ship_presentations.schema.yml");
        var row = (JObject)document["ShipPresentations"]![0]!;
        row["Thrusters"] = JArray.Parse(spans);
        AssertSchema(document, "ship_presentations.schema.yml", false);
        row.Remove("Thrusters");
        row["ReverseThrusters"] = JArray.Parse(spans);
        AssertSchema(document, "ship_presentations.schema.yml", false);
        row.Remove("ReverseThrusters");
        row["SideThrusters"] = new JObject { ["North"] = JArray.Parse(spans) };
        AssertSchema(document, "ship_presentations.schema.yml", false);
        row.Remove("SideThrusters");
        row["YawThrusters"] = new JObject { ["South"] = JArray.Parse(spans) };
        AssertSchema(document, "ship_presentations.schema.yml", false);
    }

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

    [Test]
    public void ShipModifiersAdjustShieldRateAndPointCostIndependently()
    {
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        var row = document["Ships"]![0]!["StatModifiers"]!;
        row["ShieldRegenerationPerSecond"] = 2.5;
        row["ShieldRecoveryPerSecond"] = 3.75;
        row["EnergyPerShieldPoint"] = -.25;
        AssertSchema(document, "ship_schema.yml", true);
        var modifiers = GameplayTestData.LoadShips(document).GetById("fighter").StatModifiers;
        Assert.That(modifiers.ShieldRegenerationPerSecond, Is.EqualTo(2.5));
        Assert.That(modifiers.ShieldRecoveryPerSecond, Is.EqualTo(3.75));
        Assert.That(modifiers.EnergyPerShieldPoint, Is.EqualTo(-.25));
    }

    [TestCase("Description", null)]
    [TestCase("ColliderType", "'generated'")]
    [TestCase("Health", "0")]
    [TestCase("StatModifiers", "{'Unknown':350}")]
    [TestCase("StatModifiers", "{'RechargeTime':100}")]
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
