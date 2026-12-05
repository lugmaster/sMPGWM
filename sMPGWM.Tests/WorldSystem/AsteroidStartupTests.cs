using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class AsteroidStartupTests
{
    [Test]
    public async Task InitialPreparationIncludesCacheCollisionCapacityBeforeReadiness()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var family = assets.Definitions.Fields[0].Families[0].FamilyIndex;
        var appearance = assets.Definitions.Families[family].AppearanceIndices[0];
        AsteroidFieldRecord[] fields = [new(1, 0, new(8000, 0), 1) { Radius = 2000 },
            new(2, 0, new(40000, 0), 1) { Radius = 2000 }];
        AsteroidInstanceRecord[] records = [new(1, 1, appearance, fields[0].Center, 0),
            new(2, 2, appearance, fields[1].Center, 0)];
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 3, fields, records));
            world.SpawnEntity(new EntitySpawnRecord("startup-observer", "fighter", Vector2.Zero, 0, Vector2.Zero));
            var yields = 0;
            await world.PrepareInitialAsteroidCapacityAsync(() =>
            {
                Assert.That(++yields, Is.LessThan(100));
                return Task.CompletedTask;
            }, CancellationToken.None);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
            Assert.That(world.IsAsteroidFieldReady(2), Is.False, "Cache prewarm must not activate distant fields.");
            var pool = world.GetNode<Node2D>("AsteroidPool");
            Assert.That(pool.GetChildCount(), Is.EqualTo(2));
            var shapeCapacity = 0;
            foreach (var asset in assets.Appearances) shapeCapacity = Math.Max(shapeCapacity, asset.Shapes.Count);
            foreach (var child in pool.GetChildren()) Assert.That(child.GetChildCount(), Is.EqualTo(shapeCapacity + 1));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void CancelledInitialPreparationCannotPublishReadiness()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        using var cancellation = new CancellationTokenSource();
        try
        {
            cancellation.Cancel();
            Assert.ThrowsAsync<OperationCanceledException>(async () =>
                await world.PrepareInitialAsteroidCapacityAsync(() => Task.CompletedTask, cancellation.Token));
        }
        finally { world.Clear(); world.Free(); }
    }
}
