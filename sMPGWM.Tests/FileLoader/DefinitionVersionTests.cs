using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using static sMPGWM.Tests.FileLoader.SchemaAssertions;

namespace sMPGWM.Tests.FileLoader;

public sealed class DefinitionVersionTests
{
    private const string ShipSchema = "ship_schema.yml";

    [Test]
    public void AllCataloguesRequireTheSameVersionMetadata()
    {
        var expected = ReadSchema(ShipSchema)["properties"]!;
        var schemas = Path.Combine(GameplayTestData.DirectoryPath, "schemas");
        foreach (var file in Directory.EnumerateFiles(schemas, "*.yml", SearchOption.AllDirectories))
        {
            var path = Path.GetRelativePath(schemas, file);
            var schema = ReadSchema(path);
            Assert.That((string?)schema["Version"], Is.EqualTo("6.0"), path);
            foreach (var field in new[] { "Version", "SchemaVersion" })
            {
                Assert.That((JArray)schema["required"]!, Does.Contain(new JValue(field)), path);
                Assert.That(JToken.DeepEquals(schema["properties"]![field], expected[field]), Is.True, $"{path} {field}");
            }
        }
    }

    [Test]
    public void SchemaAndLoaderAcceptMinorUpdatesOnlyForTheDataVersion()
    {
        var document = GameplayTestData.Read("ship_definitions.yml", ShipSchema);
        document["Version"] = "6.12";
        AssertSchema(document, ShipSchema, true);
        GameDataVersion.Require(document);

        document.Remove("Version");
        AssertRejected(document);
        foreach (var invalid in new JToken[] { 6.0, "5.0", "6", "6.1.0", "6.1\n" })
        {
            document["Version"] = invalid;
            AssertRejected(document);
        }
        document["Version"] = "6.12";
        document["SchemaVersion"] = "5.0";
        AssertRejected(document);
        document["SchemaVersion"] = "6.1";
        AssertRejected(document);
    }

    private static void AssertRejected(JObject document)
    {
        AssertSchema(document, ShipSchema, false);
        Assert.Throws<ArgumentException>(() => GameDataVersion.Require(document));
    }
}
