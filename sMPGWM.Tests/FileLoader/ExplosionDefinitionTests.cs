using Newtonsoft.Json.Linq;
using sMPGWM.Scripts.GameplayDataSystem;

namespace sMPGWM.Tests.FileLoader;

public sealed class ExplosionDefinitionTests
{
    [Test]
    public void BundledShipsAndStationsResolveSeparateDestructionSounds()
    {
        var data = GameplayTestData.Load();
        var shipSound = data.SoundEffects.GetById("explosion_destruction_ship");
        var stationSound = data.SoundEffects.GetById("explosion_destruction_space_station");
        foreach (var ship in data.ShipPresentations.All)
            Assert.That(ship.Explosion!.Sound, Is.SameAs(shipSound), ship.Id);
        foreach (var station in data.SpaceStationPresentations.All)
            Assert.That(station.Explosion!.Sound, Is.SameAs(stationSound), station.Id);
    }

    [Test]
    public void ShipAndStationPresentationsCanShareAnExplosionAndReuseItsSound()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "space_station_presentations.yml")
                document["SpaceStationPresentations"]![0]!["ExplosionId"] = "explosion_red";
            if (file == "explosion_definitions.yml")
            {
                var explosions = (JArray)document["ExplosionDefinitions"]!;
                GameplayTestData.Find(explosions, "explosion_red")["SoundId"] = "explosion_destruction_space_station";
            }
        });
        var shared = data.Explosions.GetById("explosion_red");
        Assert.That(data.Ships.GetById("fighter").Presentation.Explosion, Is.SameAs(shared));
        Assert.That(data.SpaceStations.GetById("trading_station").Presentation.Explosion, Is.SameAs(shared));
        Assert.That(shared.Sound, Is.SameAs(data.SoundEffects.GetById("explosion_destruction_space_station")));
        Assert.That(shared.Sound, Is.SameAs(data.Explosions.GetById("explosion_big").Sound));
    }

    [Test]
    public void SoundAndExplosionAreOptional()
    {
        var data = GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "explosion_definitions.yml")
                GameplayTestData.Find((JArray)document["ExplosionDefinitions"]!, "explosion_red").Remove("SoundId");
            if (file == "ship_presentations.yml")
                GameplayTestData.Find((JArray)document["ShipPresentations"]!, "fighter_m").Remove("ExplosionId");
            if (file == "space_station_presentations.yml")
                ((JObject)document["SpaceStationPresentations"]![0]!).Remove("ExplosionId");
        });
        Assert.That(data.ShipPresentations.GetById("fighter").Explosion!.Sound, Is.Null);
        Assert.That(data.ShipPresentations.GetById("fighter_m").Explosion, Is.Null);
        Assert.That(data.SpaceStations.GetById("trading_station").Presentation.Explosion, Is.Null);
    }

    [TestCase("ship_presentations.yml", "ShipPresentations", "ExplosionId")]
    [TestCase("explosion_definitions.yml", "ExplosionDefinitions", "SoundId")]
    [TestCase("space_station_definitions.yml", "SpaceStations", "PresentationId")]
    public void MissingReferenceReportsItsSourceAndField(string source, string root, string field)
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == source) document[root]![0]![field] = "unknown_reference";
        }));
        Assert.That(error!.CatalogueSource.FileName, Is.EqualTo(source));
        Assert.That(error.Message, Does.Contain(field).And.Contain("unknown_reference"));
    }

    [Test]
    public void FrameCountCannotExceedTheAnimationGrid()
    {
        var error = Assert.Throws<CatalogueLoadException>(() => GameplayTestData.Load(edit: (file, document) =>
        {
            if (file == "explosion_definitions.yml")
                GameplayTestData.Find((JArray)document["ExplosionDefinitions"]!, "explosion_red")["FrameCount"] = 13;
        }));
        Assert.That(error!.CatalogueSource, Is.EqualTo(GameplayCatalogueLoader.ExplosionSource));
        Assert.That(error.Message, Does.Contain("explosion_red").And.Contain("FrameCount"));
    }
}
