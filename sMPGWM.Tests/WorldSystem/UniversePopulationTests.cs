using Godot;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

public sealed class UniversePopulationTests
{
    [Test]
    public void MovingStartingAreaPreservesRelativeGeometryAndDefinitions()
    {
        var player = new PlayerSpawnerDefinition(new Vector2(640, 360), 4, 140, .5f, "development");
        var agent = new AgentSpawnerDefinition("fighter", new Vector2(640, 200), 1, 2, 1, "alien_fighter", 2, 15000, 100);
        var asteroid = new AsteroidSpawnerDefinition(1, "resources", new Vector2(-2000, 360));
        var source = new WorldPopulationDefinition(17, [player], [agent], [asteroid]);
        var spawn = new Vector2(100000, 250000);
        var moved = UniversePopulation.AtSpawn(source, spawn);
        Assert.Multiple(() =>
        {
            Assert.That(moved.Players[0].Origin, Is.EqualTo(spawn));
            Assert.That(moved.Agents[0].Position - spawn, Is.EqualTo(agent.Position - player.Origin));
            Assert.That(moved.Asteroids[0].Position - spawn, Is.EqualTo(asteroid.Position - player.Origin));
            Assert.That(moved.Players[0].Position(9) - spawn, Is.EqualTo(player.Position(9) - player.Origin));
            Assert.That(moved.Players[0].LoadoutId, Is.EqualTo(player.LoadoutId));
            Assert.That(moved.Agents[0] with { Position = agent.Position }, Is.EqualTo(agent));
            Assert.That(moved.Asteroids[0].FieldId, Is.EqualTo(1));
            Assert.That(moved.Seed, Is.EqualTo(17));
            Assert.That(source.Players[0].Origin, Is.EqualTo(player.Origin));
        });
    }
}
