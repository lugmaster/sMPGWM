using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UtilitySystem.UiComponents;

namespace sMPGWM.Tests.FileLoader;

public class SpaceStationDefinitionTests
{
    private static JObject Row() => (JObject)GameplayTestData.Read("space_station_definitions.yml",
        "space_station_schema.yml")["SpaceStations"]![0]!;

    [Test]
    public void PackagedStationPreservesFlatStatsAndDesignerHubs()
    {
        var station = SpaceStationDefinitionParser.Parse(Row(), _ => new IconDefinition(), _ => true);
        Assert.That(station.Id, Is.EqualTo("trading_station"));
        Assert.That(station.HubPoints, Has.Count.EqualTo(4));
        Assert.That(station.Health, Is.EqualTo(1500));
        Assert.That(station.HealthRegeneration, Is.EqualTo(50));
        Assert.That(station.ShieldCapacity, Is.EqualTo(1000));
        Assert.That(station.RechargeTime, Is.EqualTo(5000));
        Assert.That(station.DownTime, Is.EqualTo(8000));
    }

    [Test]
    public void HubsMayBeAbsentOrHaveArbitraryCount()
    {
        var row = Row();
        row.Remove("HubPoints");
        Assert.That(SpaceStationDefinitionParser.Parse(row, _ => new IconDefinition(), _ => true).HubPoints, Is.Empty);
        row["HubPoints"] = new JArray { new JArray(-12, 14) };
        Assert.That(SpaceStationDefinitionParser.Parse(row, _ => new IconDefinition(), _ => true).HubPoints, Has.Count.EqualTo(1));
    }

    [TestCase("Health", 0)]
    [TestCase("RechargeTime", 0)]
    [TestCase("DownTime", -1)]
    [TestCase("HealthRegeneration", -1)]
    public void InvalidStatsAreRejected(string field, double value)
    {
        var row = Row();
        row[field] = value;
        Assert.Throws<ArgumentException>(() => SpaceStationDefinitionParser.Parse(row, _ => new IconDefinition(), _ => true));
    }

    [Test]
    public void MissingTextureIsRejected()
    {
        Assert.Throws<ArgumentException>(() => SpaceStationDefinitionParser.Parse(Row(), _ => new IconDefinition(), _ => false));
    }
}
