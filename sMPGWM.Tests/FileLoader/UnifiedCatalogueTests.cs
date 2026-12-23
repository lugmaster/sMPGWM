using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.ItemSystem;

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

        Assert.That(sources, Is.EquivalentTo(SchemaAssertions.CatalogueSources()));
        Assert.That(sources[0], Is.EqualTo(ItemCatalogueLoader.TabSource));
        Assert.That(sources[1], Is.EqualTo(ItemCatalogueLoader.DropPresentationSource));
        Assert.That(sources[2], Is.EqualTo(ItemCatalogueLoader.CategorySource));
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
}
