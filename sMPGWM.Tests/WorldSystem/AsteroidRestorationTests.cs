using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.ItemSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class AsteroidRestorationTests
{
    private static AsteroidFieldLayout Layout(PreparedAsteroidCatalogue assets, Vector2 center)
    {
        var preset = assets.Definitions.Fields[0];
        var appearance = assets.Definitions.Families[preset.Families[0].FamilyIndex].AppearanceIndices[0];
        var records = new AsteroidInstanceRecord[preset.AsteroidCount.Min * assets.Definitions.Generation.Layers];
        var columns = (int)Math.Ceiling(Math.Sqrt(records.Length));
        for (var i = 0; i < records.Length; i++)
        {
            var position = center + new Vector2((i % columns - columns / 2) * 600, (i / columns - columns / 2) * 600);
            records[i] = new AsteroidInstanceRecord(i + 1, 1, appearance, position, 0);
        }
        var field = new AsteroidFieldRecord(1, 0, center, records.Length) { Radius = 8000 };
        return new AsteroidFieldLayout(98513, records.Length + 1, [field], records,
            [new AsteroidFieldArrangement(1, records)]);
    }

    private static void Warm(GameWorld world, Vector2 center)
    {
        world.SpawnEntity(new EntitySpawnRecord("00000000000000000000000000000001", "fighter", center + new Vector2(9000, 0), 0, Vector2.Zero));
        for (var tick = 0; tick < 1000 && !world.IsAsteroidFieldReady(1); tick++) world.StepAsteroids(tick);
        Assert.That(world.IsAsteroidFieldReady(1), Is.True);
    }

    private static MiningLaserItemDefinition Tool => (MiningLaserItemDefinition)GameplayDefinitions.Current.Items.GetById("mining_laser_mk1");

    [Test]
    public void InstallationRejectsRecordsDifferentFromOriginalArrangement()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets, Vector2.Zero);
        var records = new AsteroidInstanceRecord[layout.Instances.Count];
        for (var slot = 0; slot < records.Length; slot++) records[slot] = layout.Instances[slot];
        (records[0], records[1]) = (records[1], records[0]);
        var invalid = new AsteroidFieldLayout(layout.Seed, layout.NextInstanceId, [layout.Fields[0]], records,
            [layout.Arrangements[0]]);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            Assert.Throws<ArgumentException>(() => world.InstallAsteroids(assets, invalid));
            Assert.That(world.AsteroidInstanceCount, Is.Zero);
            Assert.That(world.AsteroidFields, Is.Empty);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void WholeFieldRegenerationWaitsForBoundaryShipAndResetsAllSlots()
    {
        var assets = AsteroidPreparation.Current!;
        var center = new Vector2(6000000, 6000000);
        var layout = Layout(assets, center);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallAsteroids(assets, layout);
            Warm(world, layout.Fields[0].Center);
            var record = layout.Instances[0];
            var initialMining = world.CaptureAsteroidMining(1);
            Assert.That(world.MineAsteroid(record.InstanceId, Tool with { Impact = 1e9 }, 1, record.Position, 40), Is.True);
            var deadline = world.GetAsteroidFieldDeadline(1);
            Assert.That(deadline, Is.EqualTo(40 + (long)(GameConfig.AsteroidRegenerationDelaySeconds * 60)));
            var ship = world.SpawnEntity(new EntitySpawnRecord("boundary-occupant", "fighter", record.Position, 0, Vector2.Zero));
            var second = layout.Instances[1];
            Assert.That(world.MineAsteroid(second.InstanceId, Tool with { Impact = 1e9 }, 1, second.Position, 80), Is.True);
            Assert.That(world.GetAsteroidFieldDeadline(1), Is.EqualTo(deadline));
            world.StepAsteroids(deadline);
            Assert.That(world.GetAsteroidFieldGeneration(1), Is.EqualTo(1));
            ship.Position = center + new Vector2(20000, 20000);
            var previousMining = world.CaptureAsteroidMining(1);
            world.StepAsteroids(deadline + 30);
            Assert.That(world.IsAsteroidFieldRegenerating(1), Is.True);
            Assert.That(world.IsAsteroidFieldReady(1), Is.False);
            Assert.That(world.CaptureAsteroidMining(), Is.EqualTo(previousMining), "Save snapshots stay on the complete old generation.");
            for (var step = 1; step < 1000 && world.IsAsteroidFieldRegenerating(1); step++)
            {
                world.StepAsteroids(deadline + 30 + step);
                if (world.IsAsteroidFieldRegenerating(1))
                {
                    Assert.That(world.CaptureAsteroidMining(1), Is.EqualTo(previousMining));
                    for (var slot = 0; slot < previousMining.Length; slot++)
                        Assert.That(world.GetAsteroidMiningState(previousMining[slot].Id).Snapshot,
                            Is.EqualTo(previousMining[slot]), "Ordinary lookup must not expose pending replacement rows.");
                    Assert.That(world.CaptureAsteroidField(1).Instances[0], Is.EqualTo(record));
                }
            }
            Assert.That(world.GetAsteroidFieldGeneration(1), Is.EqualTo(2));
            Assert.That(world.GetAsteroidFieldDeadline(1), Is.EqualTo(-1));
            Assert.That(world.CaptureAsteroidField(1).Instances, Is.EqualTo(layout.Instances));
            var restoredMining = world.CaptureAsteroidMining(1);
            for (var slot = 0; slot < restoredMining.Length; slot++)
            {
                Assert.That(restoredMining[slot].InitialHardness, Is.EqualTo(initialMining[slot].InitialHardness));
                Assert.That(restoredMining[slot].InitialResourceAmount, Is.EqualTo(initialMining[slot].InitialResourceAmount));
            }
            foreach (var snapshot in world.CaptureAsteroidMining(1))
            {
                Assert.That(snapshot.Active, Is.True);
                Assert.That(snapshot.Generation, Is.EqualTo(2));
                Assert.That(snapshot.CurrentHardness, Is.EqualTo(snapshot.InitialHardness));
            }
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void RepeatedIdleCallbacksShareOneFramePreparationBudget()
    {
        var rowsProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidAdmissionRowsPerFrame))!;
        var timeProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidPreparationBudgetMs))!;
        var oldRows = GameConfig.AsteroidAdmissionRowsPerFrame;
        var oldTime = GameConfig.AsteroidPreparationBudgetMs;
        var world = new GameWorld { AuthoritativeItems = true };
        var root = ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests");
        try
        {
            rowsProperty.SetValue(null, 2);
            timeProperty.SetValue(null, 10000d);
            var assets = AsteroidPreparation.Current!;
            world.SpawnEntity(new EntitySpawnRecord("budget-observer", "fighter", new(9000, 0), 0, Vector2.Zero));
            world.InstallAsteroids(assets, Layout(assets, Vector2.Zero));
            root.AddChild(world);
            for (var callback = 0; callback < 10; callback++) world._Process(0);
            Assert.That(world.GetNode<Node2D>("AsteroidPool").GetChildCount(), Is.EqualTo(2));
            Assert.That(world.IsAsteroidFieldReady(1), Is.False);
        }
        finally
        {
            if (world.GetParent() != null) root.RemoveChild(world);
            world.Clear(); world.Free();
            rowsProperty.SetValue(null, oldRows);
            timeProperty.SetValue(null, oldTime);
        }
    }

    [Test]
    public void InvalidShipGeometryBlocksDueReplacement()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets, Vector2.Zero);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallAsteroids(assets, layout);
            Warm(world, layout.Fields[0].Center);
            var record = layout.Instances[0];
            world.MineAsteroid(record.InstanceId, Tool with { Impact = 1e9 }, 1, record.Position, 40);
            var ship = world.SpawnEntity(new EntitySpawnRecord("invalid-occupant", "fighter", new(20000, 20000), 0, Vector2.Zero));
            ship.GetNode<CollisionPolygon2D>("CollisionPolygon2D").Polygon = [];
            world.StepAsteroids(world.GetAsteroidFieldDeadline(1));
            Assert.That(world.GetAsteroidFieldGeneration(1), Is.EqualTo(1));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void ClearanceCacheTracksHullEditsWithoutWarmedPolygonAllocations()
    {
        var world = new GameWorld();
        try
        {
            var ship = world.SpawnEntity(new EntitySpawnRecord("editable-hull", "fighter", Vector2.Zero, 0, Vector2.Zero));
            var collider = ship.GetNode<CollisionPolygon2D>("CollisionPolygon2D");
            var query = new AsteroidShipClearance();
            for (var i = 0; i < 10; i++) query.Prepare(ship);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 100; i++) query.Prepare(ship);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
            var previous = query.Prepare(ship);
            var initialRadius = previous.Radius;
            var polygon = collider.Polygon;
            for (var i = 0; i < polygon.Length; i++) polygon[i] *= 2;
            collider.Polygon = polygon;
            var changed = query.Prepare(ship);
            Assert.That(changed, Is.Not.SameAs(previous));
            Assert.That(changed.Radius, Is.EqualTo(initialRadius * 2).Within(.001));
            collider.Polygon = [];
            Assert.That(query.Prepare(ship).Pieces, Is.Empty);
            Assert.That(query.IsEnvelopeClear(ship, new(100000, 100000), 8000), Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void SeededMiningIsIndependentOfLoadOrderAndRestoresProgress()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets, Vector2.Zero);
        var first = new GameWorld { AuthoritativeItems = true };
        var second = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            first.InstallAsteroids(assets, layout);
            Warm(first, Vector2.Zero);
            second.InstallAsteroids(assets, layout);
            Assert.That(first.CaptureAsteroidMining(1), Is.EqualTo(second.CaptureAsteroidMining(1)));
            var rock = layout.Instances[0];
            first.MineAsteroid(rock.InstanceId, Tool with { Impact = 1 }, .01, rock.Position, 40);
            Assert.That(first.GetAsteroidFieldDeadline(1), Is.EqualTo(-1), "Partial mining must not start regeneration.");
            restored.RestoreState(first.CaptureState(40, 0));
            Assert.That(restored.CaptureAsteroidMining(1), Is.EqualTo(first.CaptureAsteroidMining(1)));
        }
        finally { first.Clear(); first.Free(); second.Clear(); second.Free(); restored.Clear(); restored.Free(); }
    }

    [Test]
    public void InstallationRejectsBadPopulationBeforePublishingNodesOrMining()
    {
        var assets = AsteroidPreparation.Current!;
        var valid = Layout(assets, Vector2.Zero);
        var records = new AsteroidInstanceRecord[valid.Instances.Count];
        for (var i = 0; i < records.Length; i++) records[i] = valid.Instances[i];
        records[^1] = records[^1] with { AppearanceIndex = int.MaxValue };
        var bad = new AsteroidFieldLayout(valid.Seed, valid.NextInstanceId, [valid.Fields[0]], records);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            Assert.Throws<ArgumentException>(() => world.InstallAsteroids(assets, bad));
            Assert.That(world.GetChildCount(), Is.Zero);
            Assert.That(world.Asteroids, Is.Null);
            Assert.That(world.AsteroidInstanceCount, Is.Zero);
            Assert.DoesNotThrow(() => world.InstallAsteroids(assets, valid));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void WarmedResidencyKeepsIdleBookkeepingAllocationFreeAndReusesShells()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets, Vector2.Zero);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var ship = world.SpawnEntity(new EntitySpawnRecord("resident", "fighter", new(9000, 0), 0, Vector2.Zero));
            world.InstallAsteroids(assets, layout);
            for (var tick = 0; tick < 1000 && !world.IsAsteroidFieldReady(1); tick++) world.StepAsteroids(tick);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
            var pool = world.GetNode<Node2D>("AsteroidPool");
            var capacity = pool.GetChildCount();
            for (var tick = 1000; tick < 1100; tick++) world.StepAsteroids(tick);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var tick = 1100; tick < 1200; tick++) world.StepAsteroids(tick);
            Assert.That(GC.GetAllocatedBytesForCurrentThread() - before, Is.Zero);
            ship.Position = new(100000, 100000);
            world.StepAsteroids(2000);
            world.StepAsteroids(3000);
            Assert.That(world.IsAsteroidFieldReady(1), Is.False);
            ship.Position = new(9000, 0);
            for (var tick = 3001; tick < 4000 && !world.IsAsteroidFieldReady(1); tick++) world.StepAsteroids(tick);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
            Assert.That(pool.GetChildCount(), Is.EqualTo(capacity));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public async Task ClientRemovalRetiresAcrossFramesAndReadmissionReusesEveryShell()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets, Vector2.Zero);
        var snapshots = new AsteroidMiningSnapshot[layout.Instances.Count];
        for (var slot = 0; slot < snapshots.Length; slot++)
            snapshots[slot] = new AsteroidMiningState(layout.Instances[slot].InstanceId, 100, 0).Snapshot;
        Assert.That(snapshots.Length, Is.GreaterThan(GameConfig.AsteroidAdmissionRowsPerFrame));
        var world = new GameWorld();
        try
        {
            await world.InstallAsteroidFieldAsync(assets, layout, snapshots, () => Task.CompletedTask, CancellationToken.None);
            Assert.That(world.MarkAsteroidFieldSynchronized(1, 1), Is.True);
            var pool = world.GetNode<Node2D>("AsteroidPool");
            var capacity = pool.GetChildCount();
            world.RemoveAsteroidField(1);
            Assert.That(world.IsAsteroidFieldReady(1), Is.False);
            Assert.That(world.PickAsteroid(layout.Instances[0].Position), Is.Null);
            world._Process(0);
            var retired = 0;
            foreach (var child in pool.GetChildren()) if (((AsteroidBody)child).AsteroidInstanceId == 0) retired++;
            Assert.That(retired, Is.InRange(1, GameConfig.AsteroidAdmissionRowsPerFrame));
            Assert.That(retired, Is.LessThan(capacity), "Retirement must not drain a whole field in one frame.");
            for (var slot = 0; slot < snapshots.Length; slot++) snapshots[slot] = snapshots[slot] with { Generation = 2 };
            await world.InstallAsteroidFieldAsync(assets, layout, snapshots, () => Task.CompletedTask, CancellationToken.None);
            Assert.That(world.MarkAsteroidFieldSynchronized(1, 2), Is.True);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
            Assert.That(pool.GetChildCount(), Is.EqualTo(capacity));
            foreach (var child in pool.GetChildren()) Assert.That(((AsteroidBody)child).Generation, Is.EqualTo(2));
        }
        finally { world.Clear(); world.Free(); }
    }

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public async Task CancellationReleasesOnlyStagedBindingsBeforeRetry(int phase)
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets, Vector2.Zero);
        var snapshots = new AsteroidMiningSnapshot[layout.Instances.Count];
        for (var slot = 0; slot < snapshots.Length; slot++)
            snapshots[slot] = new AsteroidMiningState(layout.Instances[slot].InstanceId, 100, 0).Snapshot;
        var world = new GameWorld();
        using var cancellation = new CancellationTokenSource();
        try
        {
            await world.PrepareAsteroidCapacityAsync(assets, snapshots.Length, () => Task.CompletedTask, CancellationToken.None);
            var yields = 0;
            Assert.ThrowsAsync<OperationCanceledException>(async () => await world.InstallAsteroidFieldAsync(assets, layout,
                snapshots, () =>
                {
                    yields++;
                    var cancel = phase == 0 || phase == 1 && world.AsteroidFields.Count > 0;
                    if (phase == 2)
                        foreach (var child in world.GetNode<Node2D>("AsteroidPool").GetChildren())
                            if (((AsteroidBody)child).AsteroidInstanceId != 0) { cancel = true; break; }
                    if (cancel) cancellation.Cancel();
                    return Task.CompletedTask;
                }, cancellation.Token));
            Assert.That(yields, Is.GreaterThan(0));
            Assert.That(world.AsteroidFields, Is.Empty);
            var pool = world.GetNode<Node2D>("AsteroidPool");
            foreach (var child in pool.GetChildren()) Assert.That(((AsteroidBody)child).AsteroidInstanceId, Is.Zero);
            await world.InstallAsteroidFieldAsync(assets, layout, snapshots, () => Task.CompletedTask, CancellationToken.None);
            Assert.That(world.MarkAsteroidFieldSynchronized(1, 1), Is.True);
            Assert.That(world.IsAsteroidFieldReady(1), Is.True);
            Assert.That(pool.GetChildCount(), Is.EqualTo(snapshots.Length));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public async Task RemovedAdmissionCannotResumePublication()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets, Vector2.Zero);
        var snapshots = new AsteroidMiningSnapshot[layout.Instances.Count];
        for (var slot = 0; slot < snapshots.Length; slot++)
            snapshots[slot] = new AsteroidMiningState(layout.Instances[slot].InstanceId, 100, 0).Snapshot;
        var world = new GameWorld();
        try
        {
            await world.PrepareAsteroidCapacityAsync(assets, snapshots.Length, () => Task.CompletedTask, CancellationToken.None);
            var removed = false;
            Assert.ThrowsAsync<OperationCanceledException>(async () => await world.InstallAsteroidFieldAsync(assets,
                layout, snapshots, () =>
                {
                    if (!removed && world.AsteroidFields.Count > 0)
                    {
                        removed = true;
                        world.RemoveAsteroidField(1);
                    }
                    return Task.CompletedTask;
                }, CancellationToken.None));
            Assert.That(removed, Is.True);
            Assert.That(world.AsteroidFields, Is.Empty);
            Assert.That(world.AsteroidInstanceCount, Is.Zero);
            await world.InstallAsteroidFieldAsync(assets, layout, snapshots, () => Task.CompletedTask, CancellationToken.None);
            Assert.That(world.MarkAsteroidFieldSynchronized(1, 1), Is.True);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void InvalidResourceReferencesLeaveNoPublishedPoolOrMiningState()
    {
        var assets = AsteroidRuntimeTestData.Assets(invalidResources: true);
        var layout = Layout(assets, Vector2.Zero);
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var error = Assert.Throws<ArgumentException>(() => world.InstallAsteroids(assets, layout));
            Assert.That(error!.Message, Does.Contain("invalid resource_item_id"));
            Assert.That(world.GetChildCount(), Is.Zero);
            Assert.That(world.Asteroids, Is.Null);
            Assert.That(world.AsteroidInstanceCount, Is.Zero);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void LoadingBudgetIncludesAgentsThatHaveNotSpawnedYet()
    {
        var previousBodies = GameConfig.AsteroidMaxBodies;
        var bodiesProperty = typeof(GameConfig).GetProperty(nameof(GameConfig.AsteroidMaxBodies))!;
        bodiesProperty.SetValue(null, 24576);
        try
        {
            var assets = AsteroidPreparation.Current!;
            var shapeCapacity = 1;
            foreach (var appearance in assets.Appearances) shapeCapacity = Math.Max(shapeCapacity, appearance.Shapes.Count);
            var limit = Math.Min(GameConfig.AsteroidMaxBodies, GameConfig.AsteroidMaxShapes / shapeCapacity);
            var count = assets.Definitions.Fields[1].AsteroidCount.Max * assets.Definitions.Generation.Layers;
            var columns = (int)Math.Ceiling(Math.Sqrt(count));
            var fieldCount = limit / count + 1;
            Assert.That(fieldCount, Is.LessThanOrEqualTo(sMPGWM.Scripts.NetworkSystem.WorldTopology.MaxEntities));
            var appearanceIndex = assets.Definitions.Families[assets.Definitions.Fields[1].Families[0].FamilyIndex].AppearanceIndices[0];
            var fields = new AsteroidFieldRecord[fieldCount];
            var records = new AsteroidInstanceRecord[fieldCount * count];
            for (var field = 0; field < fieldCount; field++)
            {
                var center = new Vector2(field * 100000, 0);
                fields[field] = new AsteroidFieldRecord(field + 1, 1, center, count) { Radius = 8000, SystemId = -1 };
                for (var slot = 0; slot < count; slot++)
                    records[field * count + slot] = new AsteroidInstanceRecord(field * count + slot + 1, field + 1, appearanceIndex,
                        center + new Vector2((slot % columns - columns / 2) * 250, (slot / columns - columns / 2) * 250), 0);
            }
            var layout = new AsteroidFieldLayout(1042, records.Length + 1, fields, records);
            var playersOnly = new GameWorld { AuthoritativeItems = true };
            var withAgents = new GameWorld { AuthoritativeItems = true };
            try
            {
                Assert.DoesNotThrow(() => playersOnly.InstallAsteroids(assets, layout));
                withAgents.InstallPopulation(new WorldPopulationDefinition(1042, [DevelopmentWorldFixture.DefaultPlayerSpawner],
                    [new AgentSpawnerDefinition("alien_fighter", Vector2.Zero, 0, 2, 1, "alien_fighter", fieldCount, 1000, 100)]));
                var error = Assert.Throws<InvalidOperationException>(() => withAgents.InstallAsteroids(assets, layout));
                Assert.That(error!.Message, Does.Contain("native budget"));
                Assert.That(withAgents.Entities, Is.Empty);
                Assert.That(withAgents.GetChildCount(), Is.Zero);
                Assert.That(withAgents.AsteroidFields, Is.Empty);
            }
            finally { playersOnly.Clear(); playersOnly.Free(); withAgents.Clear(); withAgents.Free(); }
        }
        finally { bodiesProperty.SetValue(null, previousBodies); }
    }

    [Test]
    public void ShipHullAcrossChunkBoundaryCannotSpawnInsideAdjacentField()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var appearance = -1;
        var rightmost = 20f;
        foreach (var member in assets.Definitions.Fields[0].Families)
            foreach (var index in assets.Definitions.Families[member.FamilyIndex].AppearanceIndices)
            {
                if (assets.Definitions.Appearances[index].CanonicalSize != new Vector2I(64, 64)) continue;
                foreach (var polygon in assets.Appearances[index].Polygons)
                    foreach (var point in polygon)
                        if (point.X > rightmost) { rightmost = point.X; appearance = index; }
            }
        Assert.That(appearance, Is.GreaterThanOrEqualTo(0));
        var edge = sMPGWM.Scripts.UniverseSystem.UniverseStreamingConfig.ChunkSize;
        var descriptor = new AsteroidFieldRecord(1, 0, new(edge - 8001, 1000), 1) { Radius = 8000 };
        var rock = new AsteroidInstanceRecord(1, 1, appearance, new(edge - 35, 1000), 0);
        var layout = new AsteroidFieldLayout(1, 2, [descriptor], [rock]);
        var probeWorld = new GameWorld();
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var probe = probeWorld.SpawnEntity(new EntitySpawnRecord("probe", "fighter", new(edge + 1, 1000), 0, Vector2.Zero));
            var query = new AsteroidShipClearance();
            var overlap = false;
            for (var y = -64; y <= 64 && !overlap; y++)
            {
                probe.Position = new(edge + 1, 1000 + y);
                overlap = !query.IsClear(query.Prepare(probe), rock, assets, assets.AllowedContactPenetration);
            }
            Assert.That(overlap, Is.True, "Fixture must cross real prepared collider geometry.");
            Assert.That(sMPGWM.Scripts.UniverseSystem.UniverseChunkCoordinator.ChunkAt(probe.Position).X, Is.EqualTo(1));
            Assert.That(sMPGWM.Scripts.UniverseSystem.UniverseChunkCoordinator.ChunkAt(descriptor.Center + Vector2.Right * descriptor.Radius).X, Is.Zero);
            world.InstallAsteroids(assets, layout);
            Assert.Throws<ArgumentException>(() => world.SpawnEntity(new EntitySpawnRecord("blocked", "fighter", probe.Position, 0, Vector2.Zero)));
            Assert.That(world.Entities, Is.Empty);
        }
        finally { world.Clear(); world.Free(); probeWorld.Clear(); probeWorld.Free(); }
    }

    [Test]
    public async Task ClientAdmissionRejectsInstanceOwnedByDepletedFieldWithoutPublishingPartialState()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var original = Layout(assets, Vector2.Zero);
        var world = new GameWorld();
        try
        {
            var initial = new AsteroidMiningState(original.Instances[0].InstanceId, 100, 0).Snapshot;
            await world.InstallAsteroidFieldAsync(assets, original, [initial], () => Task.CompletedTask, CancellationToken.None);
            var depleted = initial with { Active = false, CurrentHardness = 0, ProcessedThreshold = 10, Revision = 2, DepletionTick = 10 };
            Assert.That(world.ApplyAsteroidMining(depleted), Is.True);
            var secondField = original.Fields[0] with { FieldId = 2, Center = new(100000, 0) };
            var duplicate = original.Instances[0] with { FieldId = 2, Position = secondField.Center };
            var invalid = new AsteroidFieldLayout(1, 2, [secondField], [duplicate]);
            Assert.ThrowsAsync<ArgumentException>(async () => await world.InstallAsteroidFieldAsync(assets, invalid,
                [initial], () => Task.CompletedTask, CancellationToken.None));
            Assert.That(world.AsteroidFields.Count, Is.EqualTo(1));
            Assert.That(world.AsteroidFields.ContainsKey(2), Is.False);
            Assert.That(world.GetAsteroidMiningState(initial.Id).Snapshot, Is.EqualTo(depleted));
            var valid = new AsteroidFieldLayout(1, 3, [secondField], [duplicate with { InstanceId = 2 }]);
            await world.InstallAsteroidFieldAsync(assets, valid, [initial with { Id = 2 }], () => Task.CompletedTask, CancellationToken.None);
            Assert.That(world.MarkAsteroidFieldSynchronized(2, 1), Is.True);
            Assert.That(world.IsAsteroidFieldReady(2), Is.True);
            Assert.That(world.GetAsteroidMiningState(initial.Id).Snapshot, Is.EqualTo(depleted));
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public async Task NewerShipPositionDuringAdmissionWaitsForMiningCatchupWithoutDisconnecting()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var layout = Layout(assets, Vector2.Zero);
        var rock = layout.Instances[0];
        var world = new GameWorld();
        try
        {
            world.SetAsteroidFieldDescriptors(layout.Fields);
            world.SpawnEntity(new EntitySpawnRecord("newer-remote-position", "fighter", rock.Position, 0, Vector2.Zero));
            var baseline = new AsteroidMiningState(rock.InstanceId, 100, 0).Snapshot;
            await world.InstallAsteroidFieldAsync(assets, layout, [baseline], () => Task.CompletedTask, CancellationToken.None);
            Assert.That(world.IsAsteroidFieldReady(1), Is.False);
            Assert.That(world.AreAsteroidsReadyAt(rock.Position), Is.False);
            Assert.That(world.PickAsteroid(rock.Position), Is.Null);
            Assert.That(world.ApplyAsteroidMining(baseline with { Active = false, CurrentHardness = 0,
                ProcessedThreshold = 10, Revision = 2, DepletionTick = 10 }), Is.True);
            Assert.That(world.MarkAsteroidFieldSynchronized(1, 1), Is.True);
            Assert.That(world.AreAsteroidsReadyAt(rock.Position), Is.True);
            foreach (var child in world.GetNode<Node2D>("AsteroidPool").GetChildren())
                Assert.That(((AsteroidBody)child).AsteroidInstanceId, Is.Zero, "Catch-up must release depleted colliders before readiness.");
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public async Task HugeAdmissionEnvelopeIsRejectedBeforeNativePreparation()
    {
        var assets = AsteroidRuntimeTestData.Assets();
        var source = Layout(assets, Vector2.Zero);
        var layout = new AsteroidFieldLayout(1, 2, [source.Fields[0] with { Radius = 1000000000 }], [source.Instances[0]]);
        var world = new GameWorld();
        try
        {
            Assert.ThrowsAsync<ArgumentException>(async () => await world.InstallAsteroidFieldAsync(assets, layout,
                [new AsteroidMiningState(1, 100, 0).Snapshot], () => Task.CompletedTask, CancellationToken.None));
            Assert.That(world.GetChildCount(), Is.Zero);
            Assert.That(world.AsteroidFields, Is.Empty);
            await Task.CompletedTask;
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void SpawnChecksInactiveFieldGeometryBeforePublishingShip()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets, new Vector2(6000000, 6000000));
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallAsteroids(assets, layout);
            Assert.That(world.IsAsteroidFieldReady(1), Is.False);
            Assert.Throws<ArgumentException>(() => world.SpawnEntity(new EntitySpawnRecord("overlap", "fighter", layout.Instances[0].Position, 0, Vector2.Zero)));
            Assert.That(world.Entities, Is.Empty);
        }
        finally { world.Clear(); world.Free(); }
    }
}
