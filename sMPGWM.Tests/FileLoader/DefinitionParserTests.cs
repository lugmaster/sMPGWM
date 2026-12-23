using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class DefinitionParserTests
{
    private const string Json = """
        {"id":"fighter","tier":2,"stats":{"hull":120},"slots":["nose","tail"],"description":null}
        """;
    private const string JsonSchema = """
        {"type":"object","properties":{"tier":{"type":"integer","minimum":1}}}
        """;
    private const string Yaml = """
        id: fighter
        tier: 2
        stats: {hull: 120}
        slots: [nose, tail]
        description: null
        """;
    private const string YamlSchema = """
        type: object
        properties:
          tier: {type: integer, minimum: 1}
        """;

    [TestCase("json")]
    [TestCase("yml")]
    public void ValidatedDefinitionsPreserveCollectionsAndRejectMismatchedTypes(string extension)
    {
        var (data, schema) = extension == "json" ? (Json, JsonSchema) : (Yaml, YamlSchema);
        var path = "user://ship." + extension;
        var schemaPath = "res://ship_schema." + extension;
        var result = extension == "json"
            ? JsonParser.ValidateAndDeserialize<Ship>(data, schema, path, schemaPath)
            : YamlParser.ValidateAndDeserialize<Ship>(data, schema, path, schemaPath);
        Assert.That(result.IsSuccess, Is.True, result.Error?.ToDisplayString());
        var ship = result.Value!;
        Assert.That(ship.Id, Is.EqualTo("fighter"));
        Assert.That(ship.Tier, Is.EqualTo(2));
        Assert.That(ship.Stats["hull"], Is.EqualTo(120));
        Assert.That(ship.Slots, Is.EqualTo(new[] { "nose", "tail" }));
        Assert.That(ship.Description, Is.Null);

        var mismatch = extension == "json"
            ? JsonParser.ValidateAndDeserialize<IncompleteShip>(data, schema, path, schemaPath)
            : YamlParser.ValidateAndDeserialize<IncompleteShip>(data, schema, path, schemaPath);
        Assert.That(mismatch.Value, Is.Null);
        Assert.That(mismatch.Error!.Title, Is.EqualTo("Definition deserialization failed"));
        Assert.That(mismatch.Error.Message, Does.Contain(nameof(IncompleteShip)));
        Assert.That(mismatch.Error.SourcePath, Is.EqualTo(path));
        Assert.That(mismatch.Error.SchemaPath, Is.EqualTo(schemaPath));
    }

    [TestCase("json", """{"tier":0}""", "tier")]
    [TestCase("yml", "[]", "$")]
    public void InvalidDefinitionsIdentifyDataSchemaAndField(string extension, string data, string field)
    {
        var path = "user://ship." + extension;
        var schemaPath = "res://ship_schema." + extension;
        var result = extension == "json"
            ? JsonParser.ValidateAndReturn(data, JsonSchema, path, schemaPath)
            : YamlParser.ValidateAndReturn(data, YamlSchema, path, schemaPath);
        Assert.That(result.Value, Is.Null);
        Assert.That(result.Error!.Exception, Is.Null);
        Assert.That(result.Error.Message, Does.Contain(field));
        Assert.That(result.Error.SourcePath, Is.EqualTo(path));
        Assert.That(result.Error.SchemaPath, Is.EqualTo(schemaPath));
    }

    [TestCase("{\"id\":", "", "Invalid JSON data", "Line")]
    [TestCase("{} {}", "", "Invalid JSON data", "additional content")]
    [TestCase("{}", """{"type":"unknown"}""", "Invalid JSON schema", "schema")]
    public void JsonDiagnosticsIdentifyTheFailingStage(string data, string schema, string title, string detail)
    {
        var result = JsonParser.ValidateAndReturn(data, schema, "ship.json", "schema.json");
        Assert.That(result.Value, Is.Null);
        Assert.That(result.Error!.Title, Is.EqualTo(title));
        Assert.That(result.Error.Message, Does.Contain(detail));
    }

    [TestCase("id: [unterminated", "", "Invalid YAML data", "Line")]
    [TestCase("? {ship: [fighter, scout]}\n: active", "type: object", "Invalid YAML data", "YAML object keys")]
    [TestCase("id: fighter", "? [id, tier]\n: string", "Invalid YAML schema", "YAML object keys")]
    [TestCase("id: fighter", "- type: object", "Invalid YAML schema root", "object at its root")]
    [TestCase("abc", "type: string\npattern: '['", "YAML schema validation failed", "regex pattern")]
    public void YamlDiagnosticsIdentifyTheFailingStage(string data, string schema, string title, string detail)
    {
        var result = YamlParser.ValidateAndReturn(data, schema, "ship.yml", "schema.yml");
        Assert.That(result.Value, Is.Null);
        Assert.That(result.Error!.Title, Is.EqualTo(title));
        Assert.That(result.Error.Message, Does.Contain(detail));
    }

    [Test]
    public void JsonPreservesTimestampsAsTextAndFractionsAsNumbers()
    {
        var result = JsonParser.ValidateAndReturn("""{"timestamp":"2026-07-20T20:00:00Z","ratio":0.5}""",
            JsonSchema, "time.json", "schema.json");
        Assert.That(result.IsSuccess, Is.True, result.Error?.ToDisplayString());
        Assert.That(result.Value!["timestamp"]!.Type, Is.EqualTo(JTokenType.String));
        Assert.That(result.Value["ratio"]!.Type, Is.EqualTo(JTokenType.Float));
    }

    private sealed class Ship
    {
        public string Id { get; set; } = "";
        public int Tier { get; set; }
        public string? Description { get; set; } = "";
        public string[] Slots { get; set; } = [];
        public Dictionary<string, int> Stats { get; set; } = [];
    }

    private sealed class IncompleteShip
    {
        public string Id { get; set; } = "";
    }
}
