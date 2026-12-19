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
        ["EngineMode"] = "simple", ["EngineCruisingId"] = "engine_d_med",
        ["ColliderType"] = "provided",
        ["ColliderPoints"] = JArray.Parse("[[0,0],[10,0],[10,10],[5,5],[0,10]]"),
        ["WeaponFixturePoints"] = JArray.Parse("[[1,-15],[1,15]]"),
        ["ToolFixturePoint"] = JArray.Parse("[15,0]")
    };

    private static ShipPresentationDefinition ParsePresentation(JObject row, bool textureAvailable = true)
    {
        var (sounds, explosions) = GameplayTestData.LoadEffects();
        return ShipPresentationDefinition.Parse(row, _ => textureAvailable, explosions, sounds);
    }

    private static DefinitionSet<ShipPresentationDefinition> Presentations(JObject? row = null) =>
        new([ParsePresentation(row ?? Presentation())], GameplayCatalogueLoader.ShipPresentationSource);

    [TestCase("provided", 2, false)]
    [TestCase("provided", 3, true)]
    [TestCase("generated", 0, true)]
    public void ColliderModeValidatesRequiredPoints(string mode, int count, bool valid)
    {
        var row = Presentation();
        row["ColliderType"] = mode;
        if (count == 0) row.Remove("ColliderPoints");
        else row["ColliderPoints"] = count == 2 ? JArray.Parse("[[0,0],[10,0]]") : JArray.Parse("[[0,0],[10,0],[0,10]]");
        if (valid) Assert.DoesNotThrow(() => ParsePresentation(row));
        else Assert.Throws<ArgumentException>(() => ParsePresentation(row));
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

    [Test]
    public void DuplicateNamesAndUnavailableTexturesFail()
    {
        var document = new JObject { ["Version"] = "4.0", ["SchemaVersion"] = "4.0", ["Ships"] = new JArray(Definition(), Definition()) };
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.LoadShips(document));
        Assert.That(error!.Message, Does.Contain("ship_definitions.yml").And.Contain("fighter").And.Contain("duplicate"));
        Assert.Throws<ArgumentException>(() => ParsePresentation(Presentation(), textureAvailable: false));
    }

    [Test]
    public void InvalidGeometryFails()
    {
        Assert.That(ShipPresentationDefinition.IsUsablePolygon(new[] { Vector2.Zero, Vector2.One, Vector2.Zero }), Is.False);
        Assert.That(ShipPresentationDefinition.IsUsablePolygon(new[] { Vector2.Zero, Vector2.One, Vector2.One * 2 }), Is.False);
        Assert.That(ShipPresentationDefinition.IsUsablePolygon(new[] { Vector2.Zero, new Vector2(10,10), new Vector2(0,10), new Vector2(10,0) }), Is.False);
    }

    [TestCase(double.NaN)]
    [TestCase(double.MaxValue)]
    public void FixtureCoordinatesMustBeFiniteGodotValues(double coordinate)
    {
        for (var component = 0; component < 2; component++)
        {
            var definition = Presentation();
            definition["WeaponFixturePoints"]![0]![component] = coordinate;
            var error = Assert.Throws<ArgumentException>(() => ParsePresentation(definition));
            Assert.That(error!.Message, Does.Contain("WeaponFixturePoints"));
        }
    }

    [Test]
    public void StatModifiersMustFitFiniteRuntimeFloats()
    {
        var ship = Definition();
        var presentations = Presentations();
        var modifiers = ship["StatModifiers"]!;
        modifiers["Speed"] = double.NaN;
        Assert.That(() => ShipDefinitionParser.Parse(ship, presentations),
            Throws.TypeOf<ArgumentException>().With.Message.Contains("Speed"));
        modifiers["Speed"] = (double)float.MaxValue;
        modifiers["EnergyProduction"] = -1e100;
        Assert.That(() => ShipDefinitionParser.Parse(ship, presentations),
            Throws.TypeOf<ArgumentException>().With.Message.Contains("EnergyProduction"));
        modifiers["EnergyProduction"] = -(double)float.MaxValue;
        Assert.DoesNotThrow(() => ShipDefinitionParser.Parse(ship, presentations));
    }
}
