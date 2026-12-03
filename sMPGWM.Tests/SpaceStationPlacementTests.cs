using Godot;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;

namespace sMPGWM.Tests;

public sealed class SpaceStationPlacementTests
{
    private static UniverseManifest Universe()
    {
        var definitions = new UniverseCelestialDefinition[4];
        var types = new[] { "earth", "dark", "lava", "sun" };
        for (var i = 0; i < definitions.Length; i++)
            definitions[i] = new UniverseCelestialDefinition(types[i], "", "", false, 1, new(), [], [],
                [UniverseBodyRole.Planet], [1], 1) { Name = types[i], GameType = types[i] };
        var bodies = new UniverseBody[7];
        for (var i = 0; i < bodies.Length; i++)
            bodies[i] = new UniverseBody(i + 1, -1, 0, i == 5 ? UniverseBodyRole.Moon : i == 6 ? UniverseBodyRole.Sun : UniverseBodyRole.Planet,
                new Vector2(i * 10000, 0), 500, i < 4 ? i : 0, 0, 0, 0, Vector2.Zero, false);
        return new UniverseManifest(42, "test", new Vector2(100000, 100000), Vector2.Zero, 1, bodies, [], definitions) { ParallaxFactor = 1 };
    }

    [Test]
    public void EligiblePlanetsGetOneDeterministicStationRegardlessOfBodyOrder()
    {
        var universe = Universe();
        var definition = GameplayTestData.Load().SpaceStations.GetById("trading_station");
        var first = SpaceStationPlacement.Generate(universe, definition, 0, 180, (_, _) => true);
        Array.Reverse(universe.Bodies);
        var second = SpaceStationPlacement.Generate(universe, definition, 0, 180, (_, _) => true);
        Assert.That(first, Has.Length.EqualTo(2));
        for (var i = 0; i < first.Length; i++)
        {
            Assert.That(first[i].PlanetId, Is.EqualTo(i == 0 ? 1 : 5));
            Assert.That(first[i].Id, Is.EqualTo(second[i].Id));
            Assert.That(first[i].Position, Is.EqualTo(second[i].Position));
            Assert.That(first[i].Position.DistanceTo(new Vector2(i == 0 ? 0 : 40000, 0)), Is.EqualTo(1190.4f).Within(.01f));
        }
    }

    [Test]
    public void PlacementSearchAvoidsReservedPhysicalVolumes()
    {
        var universe = Universe();
        var definition = GameplayTestData.Load().SpaceStations.GetById("trading_station");
        var first = SpaceStationPlacement.Generate(universe, definition, 0, 180, (_, _) => true);
        var reserved = first[0].Position;
        var next = SpaceStationPlacement.Generate(universe, definition, 0, 180,
            (position, radius) => position.DistanceTo(reserved) > radius + 200);
        Assert.That(next[0].Position.DistanceTo(reserved), Is.GreaterThan(380));
    }
}
