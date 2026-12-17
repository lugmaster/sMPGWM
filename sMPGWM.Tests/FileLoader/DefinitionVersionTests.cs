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
        foreach (var source in CatalogueSources())
        {
            var path = source.DefaultDirectory + source.SchemaName;
            var schema = ReadSchema(path);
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
        document["Version"] = "4.12";
        AssertSchema(document, ShipSchema, true);
        GameDataVersion.Require(document);

        document.Remove("Version");
        AssertRejected(document);
        foreach (var invalid in new JToken[] { 4.0, "3.8", "4", "4.1.0", "4.1\n" })
        {
            document["Version"] = invalid;
            AssertRejected(document);
        }
        document["Version"] = "4.12";
        document["SchemaVersion"] = "4.1";
        AssertRejected(document);
    }

    private static void AssertRejected(JObject document)
    {
        AssertSchema(document, ShipSchema, false);
        Assert.Throws<ArgumentException>(() => GameDataVersion.Require(document));
    }
}
