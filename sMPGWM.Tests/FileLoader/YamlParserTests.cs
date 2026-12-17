using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.FileLoadingSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class YamlParserTests
{
    [Test]
    public void ImplicitAndTaggedScalarsPreserveJsonTypesInCollections()
    {
        var result = YamlParser.ParseToken("""
            implicit: [null, true, 42, 12.5, '42']
            tagged: [!!null "", !!bool true, !!int 42, !!float 12.5, !!str 42]
            quotedBoolean: "true"
            tilde: ~
            """, "ship.yml");
        Assert.That(result.IsSuccess, Is.True, result.Error?.ToDisplayString());
        var expected = new JArray(JValue.CreateNull(), true, 42, 12.5, "42");
        Assert.That(JToken.DeepEquals(result.Value!["implicit"], expected), Is.True);
        Assert.That(JToken.DeepEquals(result.Value["tagged"], expected), Is.True);
        Assert.That(result.Value["quotedBoolean"]!.Type, Is.EqualTo(JTokenType.String));
        Assert.That(result.Value["tilde"]!.Type, Is.EqualTo(JTokenType.Null));
    }

    [TestCase("# comments only", "does not contain a document")]
    [TestCase("id: fighter\n---\nid: bomber", "Exactly one YAML document")]
    [TestCase("id: fighter\nid: bomber", "Duplicate key")]
    [TestCase("? [ship, fighter]\n: active", "YAML object keys must be non-empty strings")]
    [TestCase("!!int 12x", "Invalid integer value")]
    public void AmbiguousOrMalformedInputIdentifiesTheProblem(string text, string detail)
    {
        var result = YamlParser.ParseToken(text, "ship.yml");
        Assert.That(result.Value, Is.Null);
        Assert.That(result.Error!.SourcePath, Is.EqualTo("ship.yml"));
        Assert.That(result.Error.Message, Does.Contain(detail));
    }
}
