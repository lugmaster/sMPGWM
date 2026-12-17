using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class UnifiedCatalogueTests
{
    [Test]
    public void MissingStarterItemFailsDuringAssembly()
    {
        var error = Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "engine.yml") document["Items"]![0]!["Id"] = "renamedEngine";
        }));
        Assert.That(error!.Message, Does.Contain("Starter loadout").And.Contain("ion_thruster"));
    }

    [Test]
    public void CompleteAssemblyReadsEverySourceOnceInDependencyOrder()
    {
        var sources = new List<CatalogueSource>();
        var data = GameplayCatalogueLoader.Load(source =>
        {
            sources.Add(source);
            return GameplayTestData.Read(source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName);
        }, _ => null!, _ => true);

        var expectedSources = new HashSet<CatalogueSource>(GameplayCatalogueLoader.Sources)
        {
            GameplayCatalogueLoader.ShipSource, GameplayCatalogueLoader.SpaceStationSource,
            ItemCatalogueLoader.TabSource, ItemCatalogueLoader.CategorySource
        };
        foreach (var source in ItemCatalogueLoader.ItemSources) expectedSources.Add(source);
        Assert.That(sources, Is.EquivalentTo(expectedSources));
        Assert.That(sources[0], Is.EqualTo(ItemCatalogueLoader.TabSource));
        Assert.That(sources[1], Is.EqualTo(ItemCatalogueLoader.CategorySource));
        var shipPresentations = sources.IndexOf(GameplayCatalogueLoader.ShipPresentationSource);
        var stationPresentations = sources.IndexOf(GameplayCatalogueLoader.SpaceStationPresentationSource);
        var explosions = sources.IndexOf(GameplayCatalogueLoader.ExplosionSource);
        Assert.That(explosions, Is.LessThan(shipPresentations));
        Assert.That(explosions, Is.LessThan(stationPresentations));
        Assert.That(stationPresentations, Is.LessThan(sources.IndexOf(GameplayCatalogueLoader.SpaceStationSource)));
        Assert.That(shipPresentations, Is.LessThan(sources.IndexOf(GameplayCatalogueLoader.ShipSource)));
        Assert.That(shipPresentations, Is.LessThan(sources.IndexOf(GameplayCatalogueLoader.EnemySource)));
        foreach (var source in ItemCatalogueLoader.ItemSources)
            Assert.That(sources.IndexOf(source), Is.GreaterThan(sources.IndexOf(ItemCatalogueLoader.CategorySource)));
        Assert.That(sources[^2], Is.EqualTo(sMPGWM.Scripts.EconomySystem.EconomyCatalogueLoader.StationLoadoutSource));
        Assert.That(sources[^1], Is.EqualTo(sMPGWM.Scripts.EconomySystem.EconomyCatalogueLoader.TradingPolicySource));
        var paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var source in sources) Assert.That(paths.Add(source.UserPath), Is.True, source.UserPath);
        Assert.That(data.Items.All, Is.Not.Empty);
        Assert.That(data.ItemCategories.All, Is.Not.Empty);
        Assert.That(data.Ships.All, Is.Not.Empty);
        Assert.That(data.SpaceStations.GetById("trading_station").HealthRegeneration, Is.EqualTo(50));
        foreach (var ability in data.AbilityDefinitions.All)
            Assert.That(data.AbilityDefinitions.TryGetPlan(ability.Id, out _), Is.True, ability.Id);
        Assert.That(data.SupportDiagnostics, Is.Empty);
    }

    [TestCase("Name", "Ships")]
    [TestCase("Id", "Items")]
    public void CommonParserUsesSourceIdentityAndRejectsDuplicateRows(string identity, string root)
    {
        var source = new CatalogueSource("definitions.yml", "schema.yml", root, identity);
        var document = new JObject { ["Version"] = "4.0", ["SchemaVersion"] = "4.0", [root] = new JArray(new JObject { [identity] = "same" }, new JObject { [identity] = "same" }) };
        var error = Assert.Throws<CatalogueLoadException>(() => CatalogueParser.Parse(document, source, row => (string)row[identity]!));
        Assert.That(error!.CatalogueSource, Is.SameAs(source));
        Assert.That(error.Message, Does.Contain(identity).And.Contain("duplicate").And.Contain("same"));
    }

    [TestCase("[3]")]
    [TestCase("[{\"Id\":3}]")]
    [TestCase("[{\"Id\":null}]")]
    public void InvalidIdentityShapeHasRowAndSourceContext(string rows)
    {
        var source = new CatalogueSource("broken.yml", "schema.yml", "Items");
        var document = new JObject { ["Version"] = "4.0", ["SchemaVersion"] = "4.0", ["Items"] = JArray.Parse(rows) };
        var error = Assert.Throws<CatalogueLoadException>(() => CatalogueParser.Parse(document, source, _ => 0));
        Assert.That(error!.CatalogueSource, Is.SameAs(source));
        Assert.That(error.Message, Does.Contain("row 0").And.Contain("broken.yml"));
    }
}
