using Godot;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

public sealed class UniversePopulationTests
{
    [Test]
    public void MovingStartingAreaPreservesRelativeGeometryAndDefinitions()
    {
        var player = new PlayerSpawnerDefinition(new Vector2(640, 360), 4, 140, .5f, "development");
        var second = player with { Origin = new Vector2(640, 200) };
        var source = new WorldPopulationDefinition(17, [player, second], spawnStationId: "pirate_station_t1");
        var spawn = new Vector2(100000, 250000);
        var moved = UniversePopulation.AtSpawn(source, spawn);
        Assert.Multiple(() =>
        {
            Assert.That(moved.Players[0].Origin, Is.EqualTo(spawn));
            Assert.That(moved.Players[1].Origin - spawn, Is.EqualTo(second.Origin - player.Origin));
            Assert.That(moved.Players[0].Position(9) - spawn, Is.EqualTo(player.Position(9) - player.Origin));
            Assert.That(moved.Players[0].LoadoutId, Is.EqualTo(player.LoadoutId));
            Assert.That(moved.SpawnStationId, Is.EqualTo("pirate_station_t1"));
            Assert.That(moved.Seed, Is.EqualTo(17));
            Assert.That(source.Players[0].Origin, Is.EqualTo(player.Origin));
        });
    }
}
