using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.FileLoader;

internal static class SchemaAssertions
{
    internal static IEnumerable<CatalogueSource> CatalogueSources()
    {
        yield return GameplayCatalogueLoader.ShipSource;
        yield return GameplayCatalogueLoader.SpaceStationSource;
        yield return ItemCatalogueLoader.TabSource;
        yield return ItemCatalogueLoader.CategorySource;
        foreach (var source in GameplayCatalogueLoader.Sources) yield return source;
        foreach (var source in ItemCatalogueLoader.ItemSources) yield return source;
    }

    internal static JObject ReadSchema(string schema)
    {
        var result = YamlParser.ParseToken(SchemaText(schema), schema);
        Assert.That(result.IsSuccess, Is.True, result.Error?.ToDisplayString());
        return (JObject)result.Value!;
    }

    internal static LoadResult<JToken> AssertSchema(JObject document, string schema, bool valid) =>
        AssertSchemaText(document.ToString(), schema, valid);

    internal static LoadResult<JToken> AssertSchemaText(string text, string schema, bool valid)
    {
        var result = YamlParser.ValidateAndReturn(text, SchemaText(schema), "test", schema);
        Assert.That(result.Error?.Exception, Is.Null, result.Error?.ToDisplayString());
        Assert.That(result.IsSuccess, Is.EqualTo(valid), $"{schema}: {text}\n{result.Error?.ToDisplayString()}");
        return result;
    }

    private static string SchemaText(string schema) =>
        File.ReadAllText(Path.Combine(GameplayTestData.DirectoryPath, "schemas", schema));
}
