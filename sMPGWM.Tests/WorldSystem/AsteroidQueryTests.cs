using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class AsteroidQueryTests
{
    private static AsteroidFieldLayout Layout(PreparedAsteroidCatalogue assets, int id, Vector2 center)
    {
        var preset = assets.Definitions.Fields[0];
        var appearance = assets.Definitions.Families[preset.Families[0].FamilyIndex].AppearanceIndices[0];
        AsteroidInstanceRecord[] records =
        [
            new(id * 100 + 17, id, appearance, center - new Vector2(600, 0), 0),
            new(id * 100 + 43, id, appearance, center + new Vector2(600, 0), 0)
        ];
        return new AsteroidFieldLayout(1, id * 100 + 44,
            [new AsteroidFieldRecord(id, 0, center, records.Length) { Radius = 8000 }], records);
    }

    private static Task Install(GameWorld world, PreparedAsteroidCatalogue assets, AsteroidFieldLayout layout, long generation)
    {
        var snapshots = new AsteroidMiningSnapshot[layout.Instances.Count];
        for (var i = 0; i < snapshots.Length; i++)
            snapshots[i] = new AsteroidMiningState(layout.Instances[i].InstanceId, 100, 0).Snapshot with { Generation = generation };
        return world.InstallAsteroidFieldAsync(assets, layout, snapshots, () => Task.CompletedTask, CancellationToken.None);
    }

    [Test]
    public async Task SparseIdentitiesFollowSlotsAcrossRemovalAndReorderedReadmission()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var layout = Layout(assets, 1, Vector2.Zero);
        var world = new GameWorld();
        try
        {
            await Install(world, assets, layout, 1);
            var id = layout.Instances[1].InstanceId;
            Assert.That(world.TryGetAsteroidIdentity(id, out var field, out var generation, out var slot), Is.True);
            Assert.That((field, generation, slot), Is.EqualTo((1, 1L, 1)));
            world.RemoveAsteroidField(1);
            Assert.That(world.TryGetAsteroidIdentity(id, out _, out _, out _), Is.False);
            var reordered = new AsteroidFieldLayout(layout.Seed, layout.NextInstanceId, [layout.Fields[0]],
                [layout.Instances[1], layout.Instances[0]]);
            await Install(world, assets, reordered, 2);
            Assert.That(world.TryGetAsteroidIdentity(id, out field, out generation, out slot), Is.True);
            Assert.That((field, generation, slot), Is.EqualTo((1, 2L, 0)));
            Assert.That(world.TryResolveAsteroidIdentity(field, generation, slot, out var resolved), Is.True);
            Assert.That(resolved, Is.EqualTo(id));
            world.Clear();
            Assert.That(world.TryGetAsteroidIdentity(id, out _, out _, out _), Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public async Task RemovingFieldPreservesSharedChunkInterestAndAdvancesRevision()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var world = new GameWorld();
        var relevant = new List<int>();
        try
        {
            await Install(world, assets, Layout(assets, 1, Vector2.Zero), 1);
            var firstRevision = world.AsteroidFieldIndexRevision;
            await Install(world, assets, Layout(assets, 2, new(4000, 0)), 1);
            Assert.That(world.AsteroidFieldIndexRevision, Is.GreaterThan(firstRevision));
            world.GetRelevantAsteroidFields(Vector2.Zero, relevant);
            Assert.That(relevant, Is.EquivalentTo(new[] { 1, 2 }));
            var revision = world.AsteroidFieldIndexRevision;
            world.RemoveAsteroidField(1);
            Assert.That(world.AsteroidFieldIndexRevision, Is.GreaterThan(revision));
            world.GetRelevantAsteroidFields(Vector2.Zero, relevant);
            Assert.That(relevant, Is.EqualTo(new[] { 2 }));
            world.RemoveAsteroidField(2);
            world.GetRelevantAsteroidFields(Vector2.Zero, relevant);
            Assert.That(relevant, Is.Empty);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void ReadinessRefreshesSpeedMarginOnNextStepWithoutWarmedQueryAllocations()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var layout = Layout(assets, 1, Vector2.Zero);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallAsteroids(assets, layout);
            var ship = world.SpawnEntity(new EntitySpawnRecord("fast-observer", "fighter", new(1000000, 0), 0, Vector2.Zero));
            world.StepAsteroids(1);
            var margin = world.AsteroidReadinessMargin;
            var position = new Vector2(layout.Fields[0].Radius + (float)margin + 10, 0);
            Assert.That(world.AreAsteroidsReadyAt(position), Is.True);
            ship.Velocity = new(600000, 0);
            world.StepAsteroids(2);
            Assert.That(world.AreAsteroidsReadyAt(position), Is.False);
            var relevant = new List<int>();
            for (var i = 0; i < 10; i++)
            {
                world.AreAsteroidsReadyAt(position);
                world.GetRelevantAsteroidFields(Vector2.Zero, relevant);
            }
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++)
            {
                world.AreAsteroidsReadyAt(position);
                world.GetRelevantAsteroidFields(Vector2.Zero, relevant);
            }
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
        }
        finally { world.Clear(); world.Free(); }
    }
}
