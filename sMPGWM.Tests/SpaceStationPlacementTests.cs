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

    [Test]
    public void EveryEligiblePlanetGetsAllServicesWithUniqueIdsAndClearance()
    {
        var universe = Universe();
        var definitions = GameplayTestData.Load().SpaceStations.All;
        static float Radius(int index) => 180 + index * 30;
        var first = SpaceStationPlacement.GenerateServices(universe, definitions, Radius, (_, _) => true);
        Array.Reverse(universe.Bodies);
        var second = SpaceStationPlacement.GenerateServices(universe, definitions, Radius, (_, _) => true);
        Assert.That(first, Has.Length.EqualTo(8));
        var ids = new HashSet<long>();
        var services = new Dictionary<int, HashSet<string>>();
        for (var i = 0; i < first.Length; i++)
        {
            var station = first[i];
            Assert.That(ids.Add(station.Id), Is.True);
            Assert.That(station.Id, Is.EqualTo(second[i].Id));
            Assert.That(station.DefinitionIndex, Is.EqualTo(second[i].DefinitionIndex));
            Assert.That(station.Position, Is.EqualTo(second[i].Position));
            if (!services.TryGetValue(station.PlanetId, out var planetServices))
                services.Add(station.PlanetId, planetServices = new HashSet<string>(StringComparer.Ordinal));
            Assert.That(planetServices.Add(station.Definition.Id), Is.True);
            for (var prior = 0; prior < i; prior++)
            {
                var separation = Radius(station.DefinitionIndex) + Radius(first[prior].DefinitionIndex) + 64;
                Assert.That(station.Position.DistanceTo(first[prior].Position), Is.GreaterThanOrEqualTo(separation));
            }
        }
        foreach (var planetServices in services.Values)
            Assert.That(planetServices, Is.EquivalentTo(new[]
                { "trading_station", "refinery_station", "manufacturing_station", "armory_station" }));
    }

    [Test]
    public void PirateFixtureAddsOneStationNearSpawnAndAvoidsBlockedDirections()
    {
        var universe = Universe();
        var definitions = GameplayTestData.Load().SpaceStations;
        var index = definitions.GetIndexById("pirate_station_t1");
        var stations = SpaceStationPlacement.GenerateServices(universe, definitions.All, _ => 180, (_, _) => true, index);
        Assert.That(stations, Has.Length.EqualTo(9));
        var pirate = stations[^1];
        Assert.That(pirate.DefinitionIndex, Is.EqualTo(index));
        Assert.That(pirate.PlanetId, Is.EqualTo(universe.SpawnBodyId));
        Assert.That(pirate.Position, Is.EqualTo(universe.SpawnPosition + Vector2.Up * 1800));
        var blocked = SpaceStationPlacement.GenerateServices(universe, definitions.All, _ => 180,
            (position, radius) => position.DistanceTo(pirate.Position) > radius + 200, index);
        Assert.That(blocked[^1].Position.DistanceTo(pirate.Position), Is.GreaterThan(380));
        Assert.That(blocked[^1].Position.DistanceTo(universe.SpawnPosition), Is.EqualTo(1800).Within(.01f));
    }

    [Test]
    public void AllServiceTypesRespectReservedVolumes()
    {
        var universe = Universe();
        var definitions = GameplayTestData.Load().SpaceStations.All;
        var first = SpaceStationPlacement.GenerateServices(universe, definitions, _ => 180, (_, _) => true);
        var reserved = first[0].Position;
        var next = SpaceStationPlacement.GenerateServices(universe, definitions, _ => 180,
            (position, radius) => position.DistanceTo(reserved) > radius + 500);
        foreach (var station in next)
            Assert.That(station.Position.DistanceTo(reserved), Is.GreaterThan(680));
    }
}
