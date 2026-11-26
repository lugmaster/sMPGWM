using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.WorldSystem;

[Category("Godot")]
public sealed class AsteroidRestorationTests
{
    [Test]
    public void UniverseScaleClearanceSupportsJoinsAndRestorationWithoutLosingOverlapChecks()
    {
        var assets = AsteroidPreparation.Current!;
        var original = Layout(assets);
        var offset = new Vector2(60000, 230000);
        var fields = new AsteroidFieldRecord[original.Fields.Count];
        var instances = new AsteroidInstanceRecord[original.Instances.Count];
        for (var i = 0; i < fields.Length; i++) fields[i] = original.Fields[i] with { Center = original.Fields[i].Center + offset };
        for (var i = 0; i < instances.Length; i++) instances[i] = original.Instances[i] with { Position = original.Instances[i].Position + offset };
        var layout = new AsteroidFieldLayout(original.Seed, original.NextInstanceId, fields, instances);
        var source = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            source.InstallAsteroids(assets, layout);
            for (var i = 0; i < 10; i++)
                Assert.DoesNotThrow(() => source.SpawnEntity(new EntitySpawnRecord(Guid.NewGuid().ToString("N"),
                    "fighter", offset + new Vector2(640 + i * 140, 360), i * .2f, Vector2.Zero)));
            var blocked = new EntitySpawnRecord(Guid.NewGuid().ToString("N"), "fighter", instances[0].Position, 0, Vector2.Zero);
            Assert.Throws<ArgumentException>(() => source.SpawnEntity(blocked));
            Assert.DoesNotThrow(() => restored.RestoreState(source.CaptureState(0, 0)));
            Assert.That(restored.Entities.Count, Is.EqualTo(10));
        }
        finally { source.Clear(); source.Free(); restored.Clear(); restored.Free(); }
    }

    [Test]
    public void DepletedAsteroidAllowsSpawnAndRestoresDeadlineUntilRespawnVolumeIsClear()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets);
        var source = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        var tool = (sMPGWM.Scripts.ItemSystem.MiningLaserItemDefinition)sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitions.Current.Items.GetById("mining_laser_mk1");
        try
        {
            source.InstallAsteroids(assets, layout);
            var asteroid = layout.Instances[0];
            Assert.That(source.MineAsteroid(asteroid.InstanceId, tool with { Impact = 10000 }, 0.5, asteroid.Position, 40), Is.True);
            var destroyed = source.AsteroidMiningStates[asteroid.InstanceId].Snapshot;
            Assert.That(destroyed.Active, Is.False);
            Assert.That(destroyed.RespawnTick, Is.EqualTo(10840));
            var ship = source.SpawnEntity(new EntitySpawnRecord(Guid.NewGuid().ToString("N"), "fighter", asteroid.Position, 0, Vector2.Zero));
            var saved = source.CaptureState(40, 0);
            restored.RestoreState(saved);
            Assert.That(restored.AsteroidMiningStates[asteroid.InstanceId].Snapshot, Is.EqualTo(destroyed));
            restored.StepAsteroids(10839);
            Assert.That(restored.AsteroidMiningStates[asteroid.InstanceId].Snapshot.Active, Is.False);
            restored.StepAsteroids(10840);
            Assert.That(restored.AsteroidMiningStates[asteroid.InstanceId].Snapshot.Active, Is.False);
            restored.Entities[ship.EntityId].Position = new(1000, 1000);
            restored.StepAsteroids(10870);
            var respawned = restored.AsteroidMiningStates[asteroid.InstanceId].Snapshot;
            Assert.That(respawned.Active, Is.True);
            Assert.That(respawned.Generation, Is.EqualTo(destroyed.Generation + 1));
            Assert.That(respawned.CurrentHardness, Is.EqualTo(destroyed.InitialHardness));
            Assert.That(restored.ApplyAsteroidMining(destroyed with { Revision = 999 }), Is.False);
        }
        finally { source.Clear(); source.Free(); restored.Clear(); restored.Free(); }
    }

    [Test]
    public void MiningRemovesRayCollisionBeforeNextMiner()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets);
        var world = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        using var query = new sMPGWM.Scripts.CollisionSystem.HitscanQuery();
        var tool = (sMPGWM.Scripts.ItemSystem.MiningLaserItemDefinition)sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitions.Current.Items.GetById("mining_laser_mk1");
        try
        {
            world.InstallAsteroids(assets, layout);
            foreach (StaticBody2D body in world.GetNode<Node2D>("AsteroidPool").GetChildren())
            {
                body.ForceUpdateTransform();
                PhysicsServer2D.BodySetState(body.GetRid(), PhysicsServer2D.BodyState.Transform, body.GlobalTransform);
            }
            var record = layout.Instances[0];
            var ship = world.SpawnEntity(new EntitySpawnRecord(Guid.NewGuid().ToString("N"), "fighter", new(-1000, -1000), 0, Vector2.Zero));
            var polygon = assets.Appearances[record.AppearanceIndex].Shapes[0].Points;
            var center = Vector2.Zero;
            foreach (var point in polygon) center += point;
            center = new Transform2D(record.Rotation, record.Position) * (center / polygon.Length);
            query.PrepareTool(world, ship);
            var hit = query.Cast(ship, center + Vector2.Left * 500, center);
            Assert.That(hit.AsteroidInstanceId, Is.EqualTo(record.InstanceId));
            Assert.That(world.MineAsteroid(record.InstanceId, tool with { Impact = 10000 }, 0.5, hit.Position, 1), Is.True);
            var after = query.Cast(ship, center + Vector2.Left * 500, center);
            Assert.That(after.AsteroidInstanceId, Is.Zero);
            Assert.That(world.MineAsteroid(record.InstanceId, tool, 0.5, center, 1), Is.False);
        }
        finally { world.Clear(); world.Free(); }
    }

    [Test]
    public void SolverToleratedContactCanBeInstalledAndRestored()
    {
        var assets = AsteroidPreparation.Current!;
        Assert.That(assets.AllowedContactPenetration, Is.GreaterThan(0));
        var layout = Layout(assets);
        var obstacle = layout.Instances[0];
        var transform = new Transform2D(obstacle.Rotation, obstacle.Position);
        var rightmost = new Vector2(float.NegativeInfinity, 0);
        foreach (var shape in assets.Appearances[obstacle.AppearanceIndex].Shapes)
            foreach (var point in shape.Points)
            {
                var worldPoint = transform * point;
                if (worldPoint.X > rightmost.X) rightmost = worldPoint;
            }
        var definition = sMPGWM.Scripts.GameplayDataSystem.GameplayDefinitions.Current.Ships.GetById("fighter");
        var leftmost = new Vector2(float.PositiveInfinity, 0);
        foreach (var point in definition.ColliderPoints)
            if (point.X < leftmost.X) leftmost = point;
        var position = rightmost - leftmost - new Vector2(assets.AllowedContactPenetration * 0.8f, 0);
        var shipPolygon = new Vector2[definition.ColliderPoints.Count];
        for (var i = 0; i < shipPolygon.Length; i++) shipPolygon[i] = definition.ColliderPoints[i] + position;
        var penetration = 0.0;
        foreach (var shipPiece in Geometry2D.DecomposePolygonInConvex(shipPolygon))
            foreach (var shape in assets.Appearances[obstacle.AppearanceIndex].Shapes)
            {
                var points = shape.Points;
                for (var i = 0; i < points.Length; i++) points[i] = transform * points[i];
                penetration = Math.Max(penetration, ConvexOverlapDepth.Measure(shipPiece, points));
            }
        Assert.That(penetration, Is.GreaterThan(0.001), "The regression must contain real penetration, not merely touching bounds.");
        Assert.That(penetration, Is.LessThanOrEqualTo(assets.AllowedContactPenetration));
        var source = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            source.SpawnEntity(new EntitySpawnRecord(Guid.NewGuid().ToString("N"), "fighter", position, 0, Vector2.Zero));
            Assert.DoesNotThrow(() => source.InstallAsteroids(assets, layout));
            var state = source.CaptureState(0, 0);
            Assert.DoesNotThrow(() => restored.RestoreState(state));
            Assert.That(restored.Asteroids!.Instances, Is.EqualTo(layout.Instances));
        }
        finally { source.Clear(); source.Free(); restored.Clear(); restored.Free(); }
    }

    private static AsteroidFieldLayout Layout(PreparedAsteroidCatalogue assets)
    {
        var plain = -1;
        var resource = -1;
        var preset = assets.Definitions.Fields[0];
        foreach (var appearance in assets.Definitions.Appearances)
        {
            if (appearance.AtlasId != preset.AtlasId || appearance.ArchetypeId != preset.ArchetypeId) continue;
            if (appearance.TypeId == "plain" && plain < 0) plain = appearance.CatalogueIndex;
            else if (appearance.TypeId != "plain" && resource < 0) resource = appearance.CatalogueIndex;
        }
        return new AsteroidFieldLayout(98513, 42, [new AsteroidFieldRecord(1, 0, Vector2.Zero, 2)],
            [new AsteroidInstanceRecord(17, 1, plain, new(-150, 0), 1.2f),
                new AsteroidInstanceRecord(41, 1, resource, new(150, 0), 2.3f)]);
    }

    [Test]
    public void CaptureRestoreRetainsContentSeedTransformsAndNextIdentity()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets);
        var world = new GameWorld { AuthoritativeItems = true };
        var restored = new GameWorld { AuthoritativeItems = true };
        try
        {
            world.InstallAsteroids(assets, layout);
            var saved = world.CaptureState(0, 0);
            Assert.That(saved.Asteroids!.ContentChecksum, Is.EqualTo(assets.Checksum));
            world.Clear();
            Assert.That(world.Asteroids, Is.Null);
            Assert.That(world.GetChildCount(), Is.Zero);
            restored.RestoreState(saved);
            Assert.That(restored.Asteroids!.Seed, Is.EqualTo(layout.Seed));
            Assert.That(restored.Asteroids.NextInstanceId, Is.EqualTo(42));
            Assert.That(restored.Asteroids.Fields, Is.EqualTo(layout.Fields));
            Assert.That(restored.Asteroids.Instances, Is.EqualTo(layout.Instances));
            restored.InstallAsteroids(assets, new AsteroidBaseline(Guid.NewGuid(), 1, layout.Fields, layout.Instances));
            Assert.That(restored.GetChildCount(), Is.EqualTo(1));
            Assert.That(restored.Asteroids.Seed, Is.EqualTo(layout.Seed));
            restored.Clear();
            Assert.That(restored.GetChildCount(), Is.Zero);
        }
        finally { world.Clear(); world.Free(); restored.Clear(); restored.Free(); }
    }

    [Test]
    public void IncompatibleContentFailsBeforeAnyWorldNodesAreConstructed()
    {
        var assets = AsteroidPreparation.Current!;
        var saved = new RestoredWorldState(0, 0, 0, [], [], asteroids:
            new RestoredAsteroidState("different-content", Layout(assets)));
        var world = new GameWorld { AuthoritativeItems = true };
        try
        {
            var error = Assert.Throws<ArgumentException>(() => world.RestoreState(saved));
            Assert.That(error!.Message, Does.Contain("incompatible"));
            Assert.That(world.GetChildCount(), Is.Zero);
            Assert.That(world.Asteroids, Is.Null);
            Assert.That(world.IsRestored, Is.False);
        }
        finally { world.Free(); }
    }

    [Test]
    public void InstalledAndRestoredObstaclesRejectOverlappingShipShapesBeforePublication()
    {
        var assets = AsteroidPreparation.Current!;
        var layout = Layout(assets);
        var source = new GameWorld { AuthoritativeItems = true };
        var target = new GameWorld { AuthoritativeItems = true };
        try
        {
            source.InstallAsteroids(assets, layout);
            var blocked = new EntitySpawnRecord(Guid.NewGuid().ToString("N"), "fighter", layout.Instances[0].Position, 0, Vector2.Zero);
            Assert.Throws<ArgumentException>(() => source.SpawnEntity(blocked));
            Assert.That(source.Entities, Is.Empty);
            source.SpawnEntity(blocked with { Position = new Vector2(1000, 1000) });
            var saved = source.CaptureState(0, 0);
            var overlapping = saved.Ships[0] with { Entity = blocked };
            var invalid = new RestoredWorldState(0, 0, 0, [overlapping], [], asteroids: saved.Asteroids);
            Assert.Throws<ArgumentException>(() => target.RestoreState(invalid));
            Assert.That(target.GetChildCount(), Is.Zero);
            Assert.That(target.Asteroids, Is.Null);
        }
        finally { source.Clear(); source.Free(); target.Clear(); target.Free(); }
    }
}
