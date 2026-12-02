using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Tests;

public sealed class AsteroidTypeTests
{
    [Test]
    public void ResourceTypesResolveOnlyRealResourceItems()
    {
        var types = AsteroidTypeLoader.Load(_ => Document());
        var items = GameplayTestData.Load().Items;
        Assert.DoesNotThrow(() => AsteroidTypeLoader.ValidateResourceItems(types, items));
        Assert.That(types.GetById("plain").ResourceItemId, Is.Null);
        Assert.That(types.GetById("ore_iron").ResourceItemId, Is.EqualTo("iron_ore"));
        var document = Document();
        document["types"]![1]!["resource_item_id"] = "missing_ore";
        var invalid = AsteroidTypeLoader.Load(_ => document);
        Assert.Throws<ArgumentException>(() => AsteroidTypeLoader.ValidateResourceItems(invalid, items));
        document["types"]![1]!["resource_item_id"] = "mining_laser_mk1";
        invalid = AsteroidTypeLoader.Load(_ => document);
        Assert.Throws<ArgumentException>(() => AsteroidTypeLoader.ValidateResourceItems(invalid, items));
    }

    [Test]
    public void PlainCannotMapToAnItemAndResourceTypesRequireOne()
    {
        var document = Document();
        document["types"]![0]!["resource_item_id"] = "iron_ore";
        Assert.Throws<CatalogueLoadException>(() => AsteroidTypeLoader.Load(_ => document));
        document = Document();
        ((JObject)document["types"]![1]!).Remove("resource_item_id");
        Assert.Throws<CatalogueLoadException>(() => AsteroidTypeLoader.Load(_ => document));
    }

    private static JObject Document() => (JObject)GameplayTestData.Read(
        "world/asteroids/asteroid_types.yml", "world/asteroids/asteroid_types.schema.yml").DeepClone();

    [Test]
    public void CurrentContentLoadsInOrdinalOrder()
    {
        var document = Document();
        var result = AsteroidTypeLoader.Load(_ => document);
        Assert.That(result.All.Count, Is.EqualTo(8));
        Assert.That(result.GetById("plain").ResourceAmount.Max, Is.Zero);
        for (var i = 1; i < result.All.Count; i++)
            Assert.That(StringComparer.Ordinal.Compare(result.All[i - 1].Id, result.All[i].Id), Is.LessThan(0));
        var rows = (JArray)document["types"]!;
        var first = rows[0];
        rows.RemoveAt(0);
        rows.Add(first);
        var reordered = AsteroidTypeLoader.Load(_ => document);
        Assert.That(reordered.All, Is.EqualTo(result.All));
    }

    [TestCase("resource_amount")]
    [TestCase("hardness")]
    public void ReversedRangesIdentifyTypeAndProperty(string property)
    {
        var document = Document();
        document["types"]![1]![property]!["min"] = 999;
        var error = Assert.Throws<CatalogueLoadException>(() => AsteroidTypeLoader.Load(_ => document));
        Assert.That(error!.Message, Does.Contain("ore_iron").And.Contain(property));
    }

    [Test]
    public void DuplicateIdsAreRejected()
    {
        var document = Document();
        document["types"]![1]!["id"] = "plain";
        Assert.Throws<CatalogueLoadException>(() => AsteroidTypeLoader.Load(_ => document));
    }
}
