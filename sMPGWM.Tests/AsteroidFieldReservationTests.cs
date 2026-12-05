using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.UniverseSystem;
using sMPGWM.Scripts.WorldSystem;
namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AsteroidFieldReservationTests
{
    [TestCase("small")]
    [TestCase("medium")]
    [TestCase("large")]
    public async Task FieldsRespectActualStationsApproachesAndSpawns(string size)
    {
        var preset = UniverseSizeCatalog.Parse(Godot.FileAccess.GetFileAsString(UniverseSizeCatalog.DefaultPath),
            Godot.FileAccess.GetFileAsString(UniversePreset.DefaultPath), size);
        var universe = UniverseGenerator.Generate(preset) with { ParallaxFactor = 0.6f };
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var catalogue = AsteroidCatalogueLoader.Load(source => GameplayTestData.Read(source.DefaultDirectory + source.FileName,
            source.DefaultDirectory + source.SchemaName), _ => new Vector2I(4096, 4096));
        var population = UniversePopulation.AtSpawn(DevelopmentWorldFixture.Create(false, true, unchecked((ulong)universe.Seed)), universe.SpawnPosition);
        var stations = WorldStationPopulation.Generate(universe, population);
        var reservations = AsteroidWorldReservations.Create(catalogue, population, stations);
        var layout = await AsteroidFieldGenerator.GenerateUniverseAsync(catalogue, universe, reservations, 4, 256 * 1024 * 1024, () => Task.CompletedTask);
        Assert.That(stations, Is.Not.Empty);
        Assert.That(layout.Fields, Is.Not.Empty);
        foreach (var field in layout.Fields)
        {
            foreach (var reservation in reservations)
            {
                var delta = field.Center - reservation.Center;
                var distanceSquared = (double)delta.X * delta.X + (double)delta.Y * delta.Y;
                var radius = (double)field.Radius + reservation.Radius;
                Assert.That(distanceSquared, Is.GreaterThan(radius * radius), $"Field {field.FieldId} overlaps {reservation.Reason}.");
            }
            if (field.SystemId >= 0)
            {
                var system = universe.Systems[field.SystemId];
                Assert.That(field.Center.DistanceTo(system.Position) + field.Radius, Is.LessThanOrEqualTo(system.Radius + 0.1));
            }
            else foreach (var system in universe.Systems)
                Assert.That(field.Center.DistanceTo(system.Position), Is.GreaterThan(field.Radius + system.Radius));
        }
    }
}
