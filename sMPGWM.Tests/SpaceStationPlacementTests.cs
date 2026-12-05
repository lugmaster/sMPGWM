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
                [UniverseBodyRole.Planet], [1], 1) { Name = types[i], GameType = types[i], SupportsSpaceStation = i == 0 };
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
    public void AuthoredEligibilityOverridesGameTypeAndStillRequiresAPlanet()
    {
        var universe = Universe();
        universe.Celestials[0] = universe.Celestials[0] with { SupportsSpaceStation = false };
        universe.Celestials[1] = universe.Celestials[1] with { SupportsSpaceStation = true };
        universe.Celestials[2] = universe.Celestials[2] with { GameType = "modded_world", SupportsSpaceStation = true };
        universe.Celestials[3] = universe.Celestials[3] with { SupportsSpaceStation = true };
        universe.Bodies[5] = universe.Bodies[5] with { CelestialIndex = 1 };
        universe.Bodies[6] = universe.Bodies[6] with { CelestialIndex = 1 };
        var definition = GameplayTestData.Load().SpaceStations.GetById("trading_station");

        var stations = SpaceStationPlacement.Generate(universe, definition, 0, 180, (_, _) => true);

        Assert.That(stations, Has.Length.EqualTo(3));
        for (var i = 0; i < stations.Length; i++) Assert.That(stations[i].PlanetId, Is.EqualTo(i + 2));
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
