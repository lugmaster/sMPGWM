using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class AsteroidLifecycleTests
{
    [Test]
    public void LargeRetirementDoesNotBlockUnrelatedAdmission()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var family = assets.Definitions.Fields[0].Families[0].FamilyIndex;
        var appearance = assets.Definitions.Families[family].AppearanceIndices[0];
        var records = new AsteroidInstanceRecord[401];
        for (var i = 0; i < 400; i++)
            records[i] = new AsteroidInstanceRecord(i + 1, 1, appearance,
                new Vector2((i % 20 - 10) * 600, (i / 20 - 10) * 600), 0);
        records[400] = new AsteroidInstanceRecord(401, 2, appearance, new Vector2(100000, 0), 0);
        AsteroidFieldRecord[] fields = [new(1, 0, Vector2.Zero, 400) { Radius = 10000 },
            new(2, 0, new Vector2(100000, 0), 1) { Radius = 2000 }];
        var rowsProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidAdmissionRowsPerFrame))!;
        var timeProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidPreparationBudgetMs))!;
        var oldRows = GameConfig.AsteroidAdmissionRowsPerFrame;
        var oldTime = GameConfig.AsteroidPreparationBudgetMs;
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            timeProperty.SetValue(null, 10000d);
            world.InstallAsteroids(assets, new AsteroidFieldLayout(1, 402, fields, records));
            var ship = world.SpawnEntity(new EntitySpawnRecord("lifecycle-observer", "fighter", new(12000, 0), 0, Vector2.Zero));
            for (var tick = 0; tick < 1000 && !world.IsAsteroidFieldReady(1); tick++) world.StepAsteroids(tick);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
            rowsProperty.SetValue(null, 1);
            ship.Position = new Vector2(109000, 0);
            world.StepAsteroids(1000);
            var expired = 1001 + (long)(GameConfig.AsteroidPoolRetentionSeconds * 60);
            for (var step = 0; step < 20 && !world.IsAsteroidFieldReady(2); step++) world.StepAsteroids(expired + step);
            Assert.That(world.IsAsteroidFieldReady(2), Is.True);
            Assert.That(world.AsteroidFields[1].NativeState, Is.EqualTo(AsteroidNativeState.Retiring));
        }
        finally
        {
            world.Clear(); world.Free();
            rowsProperty.SetValue(null, oldRows);
            timeProperty.SetValue(null, oldTime);
        }
    }

    [Test]
    public void ClearanceFailureRetiresPreparedBindingsAndAllowsLaterDemand()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var layout = SmallLayout(assets);
        var rowsProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidAdmissionRowsPerFrame))!;
        var timeProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidPreparationBudgetMs))!;
        var oldRows = GameConfig.AsteroidAdmissionRowsPerFrame;
        var oldTime = GameConfig.AsteroidPreparationBudgetMs;
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            rowsProperty.SetValue(null, 1);
            timeProperty.SetValue(null, 10000d);
            world.InstallAsteroids(assets, layout);
            var ship = world.SpawnEntity(new EntitySpawnRecord("failed-admission-observer", "fighter", new(9000, 0), 0, Vector2.Zero));
            var pool = world.GetNode<Node2D>("AsteroidPool");
            var firstBound = false;
            for (var tick = 0; tick < 20 && !firstBound; tick++)
            {
                world.StepAsteroids(tick);
                foreach (var child in pool.GetChildren())
                    if (((AsteroidBody)child).AsteroidInstanceId == 1) firstBound = true;
            }
            Assert.That(firstBound, Is.True);
            Assert.That(world.IsAsteroidFieldReady(1), Is.False);
            ship.Position = layout.Instances[1].Position;
            Assert.Throws<ArgumentException>(() => world.StepAsteroids(30));
            ship.Position = new Vector2(9000, 0);
            for (var tick = 31; tick < 50; tick++) world.StepAsteroids(tick);
            foreach (var child in pool.GetChildren()) Assert.That(((AsteroidBody)child).AsteroidInstanceId, Is.Zero);
            Assert.That(world.AsteroidFields[1].NativeState, Is.EqualTo(AsteroidNativeState.Dormant));
            ship.Position = new Vector2(100000, 0);
            world.StepAsteroids(50);
            ship.Position = new Vector2(9000, 0);
            for (var tick = 51; tick < 80 && !world.IsAsteroidFieldReady(1); tick++) world.StepAsteroids(tick);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
        }
        finally
        {
            world.Clear(); world.Free();
            rowsProperty.SetValue(null, oldRows);
            timeProperty.SetValue(null, oldTime);
        }
    }

    [TestCase("remove-validation")]
    [TestCase("clear-validation")]
    [TestCase("clear-capacity")]
    [TestCase("remove-capacity")]
    public async Task RevokedAdmissionCannotPublishAfterYield(string phase)
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var layout = SmallLayout(assets);
        var snapshots = new AsteroidMiningSnapshot[layout.Instances.Count];
        for (var slot = 0; slot < snapshots.Length; slot++)
            snapshots[slot] = new AsteroidMiningState(layout.Instances[slot].InstanceId, 100, 0).Snapshot;
        var rowsProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidAdmissionRowsPerFrame))!;
        var oldRows = GameConfig.AsteroidAdmissionRowsPerFrame;
        var world = new GameWorld();
        try
        {
            rowsProperty.SetValue(null, 1);
            var revoked = false;
            Assert.ThrowsAsync<OperationCanceledException>(async () => await world.InstallAsteroidFieldAsync(assets,
                layout, snapshots, () =>
                {
                    var atCapacity = world.GetNodeOrNull<Node2D>("AsteroidPool") != null;
                    if (!revoked && (!phase.EndsWith("capacity", StringComparison.Ordinal) || atCapacity))
                    {
                        Assert.That(world.AsteroidFields, Is.Empty);
                        revoked = true;
                        if (phase.StartsWith("remove", StringComparison.Ordinal)) world.RemoveAsteroidField(1);
                        else world.Clear();
                    }
                    return Task.CompletedTask;
                }, CancellationToken.None));
            Assert.That(revoked, Is.True);
            Assert.That(world.AsteroidFields, Is.Empty);
            Assert.That(world.AsteroidInstanceCount, Is.Zero);
            await world.InstallAsteroidFieldAsync(assets, layout, snapshots, () => Task.CompletedTask, CancellationToken.None);
            Assert.That(world.MarkAsteroidFieldSynchronized(1, 1), Is.True);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
        }
        finally
        {
            world.Clear(); world.Free();
            rowsProperty.SetValue(null, oldRows);
        }
    }

    private static AsteroidFieldLayout SmallLayout(PreparedAsteroidCatalogue assets)
    {
        var family = assets.Definitions.Fields[0].Families[0].FamilyIndex;
        var appearance = assets.Definitions.Families[family].AppearanceIndices[0];
        AsteroidInstanceRecord[] records = [new(1, 1, appearance, Vector2.Zero, 0),
            new(2, 1, appearance, new Vector2(1000, 0), 0)];
        return new AsteroidFieldLayout(1, 3, [new AsteroidFieldRecord(1, 0, Vector2.Zero, 2) { Radius = 8000 }], records);
    }

}
