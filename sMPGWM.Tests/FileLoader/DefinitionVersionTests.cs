using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.FileLoader;

public class DefinitionVersionTests
{
    private static IEnumerable<TestCaseData> Sources()
    {
        yield return SourceCase(GameplayCatalogueLoader.ShipSource);
        yield return SourceCase(ItemCatalogueLoader.CategorySource);
        foreach (var source in GameplayCatalogueLoader.Sources)
            yield return SourceCase(source);
        foreach (var source in ItemCatalogueLoader.ItemSources)
            yield return SourceCase(source);
    }

    private static TestCaseData SourceCase(CatalogueSource source) =>
        new(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);

    [TestCaseSource(nameof(Sources))]
    public void VersionMetadataIsRequiredAndValidated(string file, string schema)
    {
        var directory = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory,
            "../../../../sMPGWM.Game/assets/game_data"));
        var yaml = File.ReadAllText(Path.Combine(directory, "entities", file));
        var schemaText = File.ReadAllText(Path.Combine(directory, "schemas", schema));
        var result = YamlParser.ValidateAndReturn(yaml, schemaText, file, schema);
        Assert.That(result.IsSuccess, Is.True, result.Error?.ToDisplayString());
        Assert.That((string?)result.Value!["Version"], Does.Match(@"^4\.[0-9]+$"));
        Assert.That((string?)result.Value!["SchemaVersion"], Is.EqualTo("4.0"));

        var document = (JObject)result.Value!;
        document.Remove("Version");
        AssertRejected(document.ToString(), schemaText, file, schema);
        foreach (var invalid in new JToken[] { new JValue(1), new JValue(1d), new JValue("invalid"), new JValue("1.0"),
                     new JValue("2.0"), new JValue("3.8"), new JValue("4.0.0"), JValue.CreateNull() })
        {
            document["Version"] = invalid;
            AssertRejected(document.ToString(), schemaText, file, schema);
        }
        document["Version"] = "4.1";
        Assert.That(YamlParser.ValidateAndReturn(document.ToString(), schemaText, file, schema).IsSuccess, Is.True);
        document["SchemaVersion"] = "3.0";
        AssertRejected(document.ToString(), schemaText, file, schema);
        document["SchemaVersion"] = "4.1";
        AssertRejected(document.ToString(), schemaText, file, schema);
    }

    private static void AssertRejected(string yaml, string schemaText, string file, string schema)
    {
        var result = YamlParser.ValidateAndReturn(yaml, schemaText, file, schema);
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        Assert.That(result.IsSuccess, Is.False, yaml);
    }
}
