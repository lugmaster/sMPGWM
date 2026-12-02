using sMPGWM.Scripts.GameplayDataSystem;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ShipSystem;
namespace sMPGWM.Tests.FileLoader;
public class ShipRegistryTests
{
    private static JObject Definition(string name = "fighter") => new()
    {
        ["name"] = name, ["description"] = "A test ship.", ["texture_path"] = "texture",
        ["collider_points"] = JArray.Parse("[[0,0],[10,0],[10,10],[5,5],[0,10]]"),
        ["weapon_fixture_points"] = JArray.Parse("[[1,-15],[1,15]]"),
        ["tool_fixture_point"] = JArray.Parse("[15,0]"),
        ["health"] = 150, ["mass"] = 1, ["stat_modifiers"] = new JObject()
    };
    [Test]
    public void RegistryCopiesCollectionsAndUsesExactNames()
    {
        var definition = Definition();
        var data = ShipDefinitionParser.Parse(definition, _ => true);
        using var runtime = new ShipRuntime(data);
        var rows = new[] { data, ShipDefinitionParser.Parse(Definition("Fighter"), _ => true) };
        var definitions = new DefinitionSet<ShipDefinition>(rows, GameplayCatalogueLoader.ShipSource);
        rows[0] = rows[1];
        definition["collider_points"]![0]![0] = 99;
        definition["weapon_fixture_points"]![0]![0] = 99;
        definition["weapon_fixture_points"] = new JArray();
        definition["health"] = 99;
        definition["mass"] = 99;
        definition["description"] = "Changed after loading.";
        definition["stat_modifiers"]!["Speed"] = 99;
        Assert.That(definitions.All, Has.Count.EqualTo(2));
        Assert.That(definitions.TryGetById("FIGHTER", out _), Is.False);
        Assert.That(definitions.GetById("fighter").ColliderPoints[0], Is.EqualTo(Vector2.Zero));
        Assert.That(data.WeaponFixturePoints, Is.EqualTo(new[] { new Vector2(1, -15), new Vector2(1, 15) }));
        Assert.That(runtime.WeaponFixturePoints, Is.SameAs(data.WeaponFixturePoints));
        Assert.That(definitions.GetById("fighter").Health, Is.EqualTo(150));
        Assert.That(definitions.GetById("fighter").Mass, Is.EqualTo(1));
        Assert.That(definitions.GetById("fighter").StatModifiers.Speed, Is.Zero);
        Assert.That(definitions.GetById("fighter").Description, Is.EqualTo("A test ship."));
        Assert.Throws<NotSupportedException>(() => ((IList<Vector2>)data.ColliderPoints)[0] = Vector2.One);
        Assert.Throws<NotSupportedException>(() => ((IList<Vector2>)runtime.WeaponFixturePoints)[0] = Vector2.One);
        Assert.Throws<NotSupportedException>(() => ((IList<ShipDefinition>)definitions.All)[0] = rows[1]);
    }
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.MaxValue)]
    public void InvalidNumbersFail(double speed)
    {
        var definition = Definition(); definition["stat_modifiers"]!["Speed"] = speed;
        Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, _ => true));
    }
    [Test]
    public void DuplicateNamesAndUnavailableTexturesFail()
    {
        var document = new JObject { ["ships"] = new JArray(Definition(), Definition()) };
        var error = Assert.Catch<ArgumentException>(() => GameplayCatalogueLoader.LoadShips(_ => document, _ => true));
        Assert.That(error!.Message, Does.Contain("ship_definitions.yml").And.Contain("fighter").And.Contain("duplicate"));
        Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(Definition(), _ => false));
        var definition = Definition(); definition["mass"] = -1;
        Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, _ => true));
    }
    [Test]
    public void InvalidGeometryFails()
    {
        Assert.That(ShipDefinitionParser.IsUsablePolygon(new[] { Vector2.Zero, Vector2.One, Vector2.Zero }), Is.False);
        Assert.That(ShipDefinitionParser.IsUsablePolygon(new[] { Vector2.Zero, Vector2.One, Vector2.One * 2 }), Is.False);
        Assert.That(ShipDefinitionParser.IsUsablePolygon(new[] { Vector2.Zero, new Vector2(10,10), new Vector2(0,10), new Vector2(10,0) }), Is.False);
    }

    [TestCase("null")]
    [TestCase("empty")]
    [TestCase("null pair")]
    [TestCase("short pair")]
    [TestCase("long pair")]
    public void InvalidFixturePointsFailBeforeRegistryCreation(string invalid)
    {
        var definition = Definition();
        definition["weapon_fixture_points"] = invalid switch
        {
            "null" => JValue.CreateNull(),
            "empty" => new JArray(),
            "null pair" => JArray.Parse("[null]"),
            "short pair" => JArray.Parse("[[1]]"),
            _ => JArray.Parse("[[1,2,3]]")
        };
        var error = Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, _ => true));
        Assert.That(error!.Message, Does.Contain("weapon_fixture_points"));
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    [TestCase(double.MaxValue)]
    [TestCase(-double.MaxValue)]
    public void FixtureCoordinatesMustBeFiniteGodotValues(double coordinate)
    {
        for (var component = 0; component < 2; component++)
        {
            var definition = Definition();
            definition["weapon_fixture_points"]![0]![component] = coordinate;
            var error = Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, _ => true));
            Assert.That(error!.Message, Does.Contain("weapon_fixture_points"));
        }
    }

    [TestCase(0d)]
    [TestCase(-1d)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void InvalidHealthFails(double health)
    {
        var definition = Definition();
        definition["health"] = health;
        Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, _ => true));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" \t\r\n")]
    public void InvalidDescriptionsFailBeforeRegistryCreation(string? description)
    {
        var definition = Definition();
        definition["description"] = description;
        var error = Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, _ => true));
        Assert.That(error!.Message, Does.Contain("description"));
    }
}
