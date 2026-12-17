using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests.FileLoader;

public class ShipDefinitionTests
{
    private static string Read(string name)
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory != null)
        {
            var path = Path.Combine(directory.FullName, "sMPGWM.Game", "assets", "game_data", name.Contains("schema") ? "schemas" : "entities", name);
            if (File.Exists(path)) return File.ReadAllText(path);
            directory = directory.Parent;
        }
        throw new FileNotFoundException(name);
    }

    [Test]
    public void PackagedFighterPreservesConfiguration()
    {
        var result = Parse(Read("ship_definitions.yml"));
        Assert.That(result.IsSuccess, Is.True, result.Error?.ToDisplayString());
        var ship = result.Value!.GetById("fighter");
        Assert.Multiple(() =>
        {
            Assert.That((string)GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml")["Version"]!, Is.EqualTo("4.0"));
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

    [TestCase("    Speed: 50", "    Speed: invalid")]
    [TestCase("    Speed: 50", "    unknown: 350.0")]
    [TestCase("  PresentationId: fighter\n", "")]
    [TestCase("PresentationId: fighter\n", "PresentationId: unknown\n")]
    [TestCase("PresentationId: fighter\n", "PresentationId: fighter\n  ColliderType: generated\n")]
    [TestCase("Name: fighter\n", "Name: \" \"\n")]
    [TestCase("Health: 150", "")]
    [TestCase("Health: 150", "Health: 0")]
    [TestCase("Health: 150", "Health: -1")]
    [TestCase("Health: 150", "Health: null")]
    [TestCase("Health: 150", "Health: invalid")]
    public void InvalidDefinitionsIdentifySource(string original, string replacement)
    {
        var result = Parse(Read("ship_definitions.yml").ReplaceLineEndings("\n").Replace(original, replacement));
        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error!.ToDisplayString(), Does.Contain("ship_definitions.yml"));
    }

    [Test]
    public void CatalogueConversionRejectsUnknownMembersAndPreservesSource()
    {
        var token = (JObject)YamlParser.ParseToken(Read("ship_definitions.yml"), "ship_definitions.yml").Value!;
        token["Ships"]![0]!["unknown_member"] = 1;
        var result = Convert(token);
        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error!.SourcePath, Is.EqualTo("ship_definitions.yml"));
        Assert.That(result.Error.SchemaPath, Is.EqualTo("ship_schema.yml"));
        Assert.That(result.Error.ToDisplayString(), Does.Contain("unknown_member"));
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
    [TestCase("null")]
    [TestCase("[]")]
    [TestCase("[[]]")]
    [TestCase("[[1]]")]
    [TestCase("[[1, 2, 3]]")]
    [TestCase("[1, 2]")]
    [TestCase("[null]")]
    [TestCase("[[\"1\", 2]]")]
    [TestCase("[[1, true]]")]
    [TestCase("[[1, null]]")]
    [TestCase("[[1, 1e100]]")]
    [TestCase("[[-1e100, 1]]")]
    public void SchemaRequiresAtLeastOneNumericCoordinatePair(string? points)
    {
        var document = GameplayTestData.Read("ship_presentations.yml", "ship_presentations.schema.yml");
        var presentation = (JObject)document["ShipPresentations"]![0]!;
        if (points == null) presentation.Remove("WeaponFixturePoints");
        else presentation["WeaponFixturePoints"] = JToken.Parse(points);

        var result = YamlParser.ValidateAndReturn(document.ToString(), Read("ship_presentations.schema.yml"),
            "ship_presentations.yml", "ship_presentations.schema.yml");
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error!.ToDisplayString(), Does.Contain("WeaponFixturePoints"));
        if (points is null or "null")
            Assert.Catch<ArgumentException>(() => GameplayTestData.LoadShips(presentations: document));
    }

    [TestCase("[[0, 0]]", 1)]
    [TestCase("[[1, -15], [1, 15]]", 2)]
    [TestCase("[[-1.5, 2.25], [0, 0], [3, -4]]", 3)]
    public void FixturePointsReachRuntimeInAuthoredOrder(string points, int count)
    {
        var coordinates = JArray.Parse(points);
        var catalogues = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "ship_presentations.yml")
                document["ShipPresentations"]![0]!["WeaponFixturePoints"] = coordinates;
        });
        var data = catalogues.Ships.GetById("fighter");
        using var runtime = new ShipRuntime(data);
        Assert.That(runtime.WeaponFixturePoints, Has.Count.EqualTo(count));
        Assert.That(runtime.WeaponFixturePoints, Is.SameAs(data.Presentation.WeaponFixturePoints));
        for (var i = 0; i < count; i++)
            Assert.That(runtime.WeaponFixturePoints[i], Is.EqualTo(new Godot.Vector2((float)coordinates[i][0]!, (float)coordinates[i][1]!)));
    }

    private static LoadResult<DefinitionSet<ShipDefinition>> Convert(JObject document)
    {
        try { return LoadResult<DefinitionSet<ShipDefinition>>.Success(GameplayTestData.LoadShips(document)); }
        catch (CatalogueLoadException error)
        {
            return LoadResult<DefinitionSet<ShipDefinition>>.Failure(new DataLoadError("Invalid ship definitions", error.Message,
                error.CatalogueSource.FileName, error.CatalogueSource.SchemaName, error));
        }
    }

    private static LoadResult<DefinitionSet<ShipDefinition>> Parse(string yaml)
    {
        var result = YamlParser.ValidateAndReturn(yaml, Read("ship_schema.yml"), "ship_definitions.yml", "ship_schema.yml");
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        if (!result.IsSuccess) return LoadResult<DefinitionSet<ShipDefinition>>.Failure(result.Error!);
        return Convert((JObject)result.Value!);
    }

    [TestCase("missing")]
    [TestCase("null")]
    [TestCase("empty")]
    [TestCase("whitespace")]
    public void DescriptionsMustBePresentAndNonblank(string mutation)
    {
        var document = GameplayTestData.Read("ship_definitions.yml", "ship_schema.yml");
        var ship = (JObject)document["Ships"]![0]!;
        if (mutation == "missing") ship.Remove("Description");
        else if (mutation == "null") ship["Description"] = JValue.CreateNull();
        else ship["Description"] = mutation switch
        {
            "empty" => "",
            _ => " \t\r\n"
        };
        var result = YamlParser.ValidateAndReturn(document.ToString(), Read("ship_schema.yml"), "ship_definitions.yml", "ship_schema.yml");
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        Assert.That(result.IsSuccess, Is.False);
        Assert.That(result.Error!.ToDisplayString(), Does.Contain("Description"));
        if (mutation is "missing" or "null")
            Assert.That(Convert(document).IsSuccess, Is.False);
    }
}
