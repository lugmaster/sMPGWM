using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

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
        Assert.That(types.GetById("ore_graphite").ResourceItemId, Is.EqualTo("graphite_regolith"));
        var minerals = new HashSet<string>();
        foreach (var item in items.All)
            if (item is ResourceItemDefinition && item.Id != "mixed_gases") minerals.Add(item.Id);
        foreach (var type in types.All)
            if (type.ResourceItemId is { } resource)
                Assert.That(minerals.Remove(resource), Is.True, resource);
        Assert.That(minerals, Is.Empty);
        var document = Document();
        document["Types"]![1]!["ResourceItemId"] = "missing_ore";
        var invalid = AsteroidTypeLoader.Load(_ => document);
        Assert.Throws<ArgumentException>(() => AsteroidTypeLoader.ValidateResourceItems(invalid, items));
        document["Types"]![1]!["ResourceItemId"] = "mining_laser_mk1";
        invalid = AsteroidTypeLoader.Load(_ => document);
        Assert.Throws<ArgumentException>(() => AsteroidTypeLoader.ValidateResourceItems(invalid, items));
    }

    [Test]
    public void PlainCannotMapToAnItemAndResourceTypesRequireOne()
    {
        var document = Document();
        document["Types"]![0]!["ResourceItemId"] = "iron_ore";
        Assert.Throws<CatalogueLoadException>(() => AsteroidTypeLoader.Load(_ => document));
        document = Document();
        ((JObject)document["Types"]![1]!).Remove("ResourceItemId");
        Assert.Throws<CatalogueLoadException>(() => AsteroidTypeLoader.Load(_ => document));
    }

    private static JObject Document() => GameplayTestData.Read(
        "worlds/asteroids/asteroid_types.yml", "worlds/asteroids/asteroid_types.schema.yml");

    [Test]
    public void CurrentContentLoadsInOrdinalOrder()
    {
        var document = Document();
        var result = AsteroidTypeLoader.Load(_ => document);
        Assert.That(result.All.Count, Is.EqualTo(17));
        Assert.That(result.GetById("plain").ResourceAmount.Max, Is.Zero);
        for (var i = 1; i < result.All.Count; i++)
            Assert.That(StringComparer.Ordinal.Compare(result.All[i - 1].Id, result.All[i].Id), Is.LessThan(0));
        var rows = (JArray)document["Types"]!;
        var first = rows[0];
        rows.RemoveAt(0);
        rows.Add(first);
        var reordered = AsteroidTypeLoader.Load(_ => document);
        Assert.That(reordered.All, Is.EqualTo(result.All));
    }

    [TestCase("ResourceAmount")]
    [TestCase("Hardness")]
    public void ReversedRangesIdentifyTypeAndProperty(string property)
    {
        var document = Document();
        document["Types"]![1]![property]!["Min"] = 999;
        var error = Assert.Throws<CatalogueLoadException>(() => AsteroidTypeLoader.Load(_ => document));
        Assert.That(error!.Message, Does.Contain("ore_iron").And.Contain(property));
    }

    [Test]
    public void DuplicateIdsAreRejected()
    {
        var document = Document();
        document["Types"]![1]!["Id"] = "plain";
        Assert.Throws<CatalogueLoadException>(() => AsteroidTypeLoader.Load(_ => document));
    }
}
