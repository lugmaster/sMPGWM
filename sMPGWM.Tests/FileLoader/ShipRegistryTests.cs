using sMPGWM.Scripts.GameplayDataSystem;
using Godot;
using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.ShipSystem;
namespace sMPGWM.Tests.FileLoader;
public class ShipRegistryTests
{
    private static JObject Definition(string name = "fighter") => new()
    {
        ["Name"] = name, ["Description"] = "A test ship.", ["PresentationId"] = "fighter",
        ["Health"] = 150, ["Mass"] = 1, ["Mechanical"] = true, ["StatModifiers"] = new JObject()
    };

    private static JObject Presentation() => new()
    {
        ["Id"] = "fighter", ["TexturePath"] = "res://texture.png",
        ["ColliderType"] = "provided",
        ["ColliderPoints"] = JArray.Parse("[[0,0],[10,0],[10,10],[5,5],[0,10]]"),
        ["WeaponFixturePoints"] = JArray.Parse("[[1,-15],[1,15]]"),
        ["ToolFixturePoint"] = JArray.Parse("[15,0]")
    };

    private static DefinitionSet<ShipPresentationDefinition> Presentations(JObject? row = null) =>
        new([ShipPresentationDefinition.Parse(row ?? Presentation(), _ => true, GameplayTestData.LoadExplosions())], GameplayCatalogueLoader.ShipPresentationSource);

    [TestCase("provided", 0, false)]
    [TestCase("provided", 2, false)]
    [TestCase("provided", 3, true)]
    [TestCase("generated", 0, true)]
    [TestCase("unknown", 3, false)]
    public void ColliderModeValidatesRequiredPoints(string mode, int count, bool valid)
    {
        var row = Presentation();
        row["ColliderType"] = mode;
        if (count == 0) row.Remove("ColliderPoints");
        else row["ColliderPoints"] = count == 2 ? JArray.Parse("[[0,0],[10,0]]") : JArray.Parse("[[0,0],[10,0],[0,10]]");
        if (valid) Assert.DoesNotThrow(() => ShipPresentationDefinition.Parse(row, _ => true, GameplayTestData.LoadExplosions()));
        else Assert.Throws<ArgumentException>(() => ShipPresentationDefinition.Parse(row, _ => true, GameplayTestData.LoadExplosions()));
    }

    [Test]
    public void RegistryCopiesCollectionsAndUsesExactNames()
    {
        var definition = Definition();
        var presentation = Presentation();
        var presentations = Presentations(presentation);
        var data = ShipDefinitionParser.Parse(definition, presentations);
        using var runtime = new ShipRuntime(data);
        var rows = new[] { data, ShipDefinitionParser.Parse(Definition("Fighter"), presentations) };
        var definitions = new DefinitionSet<ShipDefinition>(rows, GameplayCatalogueLoader.ShipSource);
        rows[0] = rows[1];
        presentation["ColliderPoints"]![0]![0] = 99;
        presentation["WeaponFixturePoints"]![0]![0] = 99;
        presentation["WeaponFixturePoints"] = new JArray();
        definition["Health"] = 99;
        definition["Mass"] = 99;
        definition["Description"] = "Changed after loading.";
        definition["StatModifiers"]!["Speed"] = 99;
        Assert.That(definitions.All, Has.Count.EqualTo(2));
        Assert.That(definitions.TryGetById("FIGHTER", out _), Is.False);
        Assert.That(definitions.GetById("fighter").Presentation.ColliderPoints[0], Is.EqualTo(Vector2.Zero));
        Assert.That(data.Presentation.WeaponFixturePoints, Is.EqualTo(new[] { new Vector2(1, -15), new Vector2(1, 15) }));
        Assert.That(runtime.WeaponFixturePoints, Is.SameAs(data.Presentation.WeaponFixturePoints));
        Assert.That(definitions.GetById("fighter").Health, Is.EqualTo(150));
        Assert.That(definitions.GetById("fighter").Mass, Is.EqualTo(1));
        Assert.That(definitions.GetById("fighter").StatModifiers.Speed, Is.Zero);
        Assert.That(definitions.GetById("fighter").Description, Is.EqualTo("A test ship."));
        Assert.Throws<NotSupportedException>(() => ((IList<Vector2>)data.Presentation.ColliderPoints)[0] = Vector2.One);
        Assert.Throws<NotSupportedException>(() => ((IList<Vector2>)runtime.WeaponFixturePoints)[0] = Vector2.One);
        Assert.Throws<NotSupportedException>(() => ((IList<ShipDefinition>)definitions.All)[0] = rows[1]);
    }
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.MaxValue)]
    public void InvalidNumbersFail(double speed)
    {
        var definition = Definition(); definition["StatModifiers"]!["Speed"] = speed;
        Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, Presentations()));
    }
    [Test]
    public void DuplicateNamesAndUnavailableTexturesFail()
    {
        var document = new JObject { ["Version"] = "4.0", ["SchemaVersion"] = "4.0", ["Ships"] = new JArray(Definition(), Definition()) };
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.LoadShips(document));
        Assert.That(error!.Message, Does.Contain("ship_definitions.yml").And.Contain("fighter").And.Contain("duplicate"));
        Assert.Throws<ArgumentException>(() => ShipPresentationDefinition.Parse(Presentation(), _ => false, GameplayTestData.LoadExplosions()));
        var definition = Definition(); definition["Mass"] = -1;
        Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, Presentations()));
    }
    [Test]
    public void InvalidGeometryFails()
    {
        Assert.That(ShipPresentationDefinition.IsUsablePolygon(new[] { Vector2.Zero, Vector2.One, Vector2.Zero }), Is.False);
        Assert.That(ShipPresentationDefinition.IsUsablePolygon(new[] { Vector2.Zero, Vector2.One, Vector2.One * 2 }), Is.False);
        Assert.That(ShipPresentationDefinition.IsUsablePolygon(new[] { Vector2.Zero, new Vector2(10,10), new Vector2(0,10), new Vector2(10,0) }), Is.False);
    }

    [TestCase("null")]
    [TestCase("empty")]
    [TestCase("null pair")]
    [TestCase("short pair")]
    [TestCase("long pair")]
    public void InvalidFixturePointsFailBeforeRegistryCreation(string invalid)
    {
        var definition = Presentation();
        definition["WeaponFixturePoints"] = invalid switch
        {
            "null" => JValue.CreateNull(),
            "empty" => new JArray(),
            "null pair" => JArray.Parse("[null]"),
            "short pair" => JArray.Parse("[[1]]"),
            _ => JArray.Parse("[[1,2,3]]")
        };
        var error = Assert.Throws<ArgumentException>(() => ShipPresentationDefinition.Parse(definition, _ => true, GameplayTestData.LoadExplosions()));
        Assert.That(error!.Message, Does.Contain("WeaponFixturePoints"));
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
            var definition = Presentation();
            definition["WeaponFixturePoints"]![0]![component] = coordinate;
            var error = Assert.Throws<ArgumentException>(() => ShipPresentationDefinition.Parse(definition, _ => true, GameplayTestData.LoadExplosions()));
            Assert.That(error!.Message, Does.Contain("WeaponFixturePoints"));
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
        definition["Health"] = health;
        Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, Presentations()));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" \t\r\n")]
    public void InvalidDescriptionsFailBeforeRegistryCreation(string? description)
    {
        var definition = Definition();
        definition["Description"] = description;
        var error = Assert.Throws<ArgumentException>(() => ShipDefinitionParser.Parse(definition, Presentations()));
        Assert.That(error!.Message, Does.Contain("Description"));
    }
}
