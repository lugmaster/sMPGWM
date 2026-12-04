using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.EconomySystem;
using sMPGWM.Scripts.ItemSystem;

namespace sMPGWM.Tests.EconomySystem;

public sealed class EconomyCatalogueTests
{
    [Test]
    public void AuthoredCataloguesProvideAllTiersAndResourcePrices()
    {
        var data = GameplayTestData.Load();
        foreach (var id in new[] { "basic", "advanced", "superior" })
        {
            var station = data.StationLoadouts.GetById(id);
            Assert.That(station.ReplenishmentIntervalTicks, Is.EqualTo(station.ReplenishmentIntervalSeconds * 60));
            Assert.That(station.RestockTargetPerItem, Is.GreaterThan(0));
        }
        foreach (var item in data.Items.All)
            if (item is ResourceItemDefinition resource)
                Assert.That(ResourcePricing.SaleUnitPrice(resource, data.TradingPolicy),
                    Is.InRange(1, ResourcePricing.PurchaseUnitPrice(resource, data.TradingPolicy)));
    }

    [TestCase("BaseValue", 0L)]
    [TestCase("BaseValue", 922337203685478L)]
    public void InvalidResourcePricesFailStartup(string field, long value) =>
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "resources.yml") document["Items"]![0]![field] = value;
        }));

    [Test]
    public void MissingResourcePriceFailsStartup() =>
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "resources.yml") ((JObject)document["Items"]![0]!).Remove("BaseValue");
        }));

    [TestCase("RestockTargetPerItem", 0L)]
    [TestCase("StartingCurrency", -1L)]
    [TestCase("ReplenishmentIntervalSeconds", 153722867280912931L)]
    public void InvalidStationTuningFailsStartup(string field, long value) =>
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "station_loadout.yml") document["StationLoadouts"]![0]![field] = value;
        }));

    [TestCase(false)]
    [TestCase(true)]
    public void MissingRequiredOrDuplicateStationTierFailsStartup(bool duplicate) =>
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "station_loadout.yml") document["StationLoadouts"]![0]!["Id"] = duplicate ? "advanced" : "unused";
        }));

    [Test]
    public void InvertedPolicyFailsStartup() =>
        Assert.Catch<ArgumentException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "trading_policy.yml") document["TraderSellBasisPoints"] = 5000;
        }));
}
