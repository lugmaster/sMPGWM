using Godot;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.CollisionSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AsteroidPoolTests
{
    private static PreparedAsteroidCatalogue Assets()
    {
        var definitions = AsteroidCatalogueLoader.Load(source => GameplayTestData.Read(
            source.DefaultDirectory + source.FileName, source.DefaultDirectory + source.SchemaName), _ => new Vector2I(4096, 4096));
        using var image = Image.CreateEmpty(8, 8, false, Image.Format.Rgba8);
        image.Fill(Colors.White);
        Vector2[][] polygons = [[new(-4, -4), new(4, -4), new(4, 4), new(-4, 4)]];
        Vector2[][] complexPolygons = [
            [new(-4, -4), new(4, -4), new(0, 0)],
            [new(4, -4), new(4, 4), new(0, 0)],
            [new(4, 4), new(-4, 4), new(-4, -4)]
        ];
        return new PreparedAsteroidCatalogue(definitions,
            [new PreparedAsteroidAppearance(image, polygons), new PreparedAsteroidAppearance(image, complexPolygons)],
            "fixture", new(0, 0, 512, 512, 0, 2, 8), 0.3f);
    }

    [Test]
    public void SharedShellsDisableCollisionAndOverwriteTransformOnReuse()
    {
        using var assets = Assets();
        var parent = new Node2D();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        try
        {
            var record = new AsteroidInstanceRecord(1, 1, 0, new(24, 48), 1.25f);
            using var pool = new AsteroidPool(parent, assets, [record]);
            Assert.That(pool.Capacity, Is.EqualTo(1));
            var root = parent.GetChild<Node2D>(0);
            Assert.That(root.GetChildCount(), Is.EqualTo(1));
            var body = root.GetChild<StaticBody2D>(0);
            var texture = assets.Appearances[0].Texture;
            Assert.That(body.Visible, Is.False);
            Assert.That(body.GetChildCount(), Is.EqualTo(4));
            Assert.That(pool.ShapeNodeCount, Is.EqualTo(3));
            Assert.That(PhysicsServer2D.BodyGetSpace(body.GetRid()).IsValid, Is.False);
            Assert.That(pool.Activate(record), Is.SameAs(body));
            var shape = body.GetChild<CollisionShape2D>(1);
            Assert.That(body.CollisionLayer, Is.EqualTo(CollisionLayers.Asteroid));
            Assert.That(body.CollisionMask & CollisionLayers.Asteroid, Is.Zero);
            Assert.That(body.Position, Is.EqualTo(record.Position));
            Assert.That(body.Rotation, Is.EqualTo(record.Rotation).Within(0.0001));
            Assert.That(shape.Shape, Is.SameAs(assets.Appearances[0].Shapes[0]));
            Assert.That(texture, Is.SameAs(assets.Appearances[0].Texture));
            Assert.That(PhysicsServer2D.BodyGetSpace(body.GetRid()).IsValid, Is.True);
            body.ForceUpdateTransform();
            PhysicsServer2D.BodySetState(body.GetRid(), PhysicsServer2D.BodyState.Transform, body.GlobalTransform);
            var ray = new RayCast2D { Position = record.Position + Vector2.Up * 20, TargetPosition = Vector2.Down * 20,
                CollisionMask = CollisionLayers.Asteroid, CollideWithAreas = false };
            parent.AddChild(ray);
            ray.ForceRaycastUpdate();
            Assert.That(ray.IsColliding(), Is.True);
            pool.Suppress(record.InstanceId);
            ray.ForceRaycastUpdate();
            Assert.That(ray.IsColliding(), Is.False, "Suppression must stop the next miner's ray before deferred pool release.");
            Assert.That(shape.Disabled, Is.False, "Suppression must avoid mutating shapes during a physics callback.");
            ray.Free();
            pool.Release(1);
            Assert.That(pool.ActiveCount, Is.Zero);
            Assert.That(body.Visible, Is.False);
            Assert.That(shape.Disabled, Is.True);
            Assert.That(body.Transform, Is.EqualTo(new Transform2D(record.Rotation, record.Position)));
            Assert.That(PhysicsServer2D.BodyGetSpace(body.GetRid()).IsValid, Is.False);
            for (var i = 2; i <= 25; i++)
            {
                var replacement = record with { InstanceId = i, Position = new(i, -i), Rotation = i * 0.02f };
                Assert.That(pool.Activate(replacement), Is.SameAs(body));
                Assert.That(body.Transform, Is.EqualTo(new Transform2D(replacement.Rotation, replacement.Position)));
                Assert.That(shape.Shape, Is.SameAs(assets.Appearances[0].Shapes[0]));
                Assert.That(body.GetChild<Sprite2D>(0).Texture, Is.SameAs(texture));
                pool.Release(i);
            }
            Assert.That(root.GetChildCount(), Is.EqualTo(1));
            pool.Dispose();
            Assert.That(GodotObject.IsInstanceValid(body), Is.False);
        }
        finally { parent.Free(); }
    }

    [Test]
    public void HoverMaterialDoesNotFollowARecycledAsteroid()
    {
        using var assets = Assets();
        using var feedback = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/shaders/ship_feedback.gdshader") };
        var parent = new Node2D();
        try
        {
            var rock = new AsteroidInstanceRecord(1, 1, 0, Vector2.Zero, 0);
            using var pool = new AsteroidPool(parent, assets, [rock]);
            var sprite = pool.Activate(rock).GetChild<Sprite2D>(0);
            pool.SetHovered(1, feedback);
            Assert.That(sprite.Material, Is.SameAs(feedback));
            pool.Suppress(1);
            Assert.That(sprite.Material, Is.Null);
            pool.Release(1);
            pool.Activate(rock);
            pool.SetHovered(1, feedback);
            Assert.That(sprite.Material, Is.SameAs(feedback));
            pool.Release(1);
            Assert.That(pool.Activate(rock with { InstanceId = 2 }).GetChild<Sprite2D>(0).Material, Is.Null);
            pool.SetHovered(2, feedback);
            pool.ReleaseAll();
            Assert.That(sprite.Material, Is.Null);
        }
        finally { parent.Free(); }
    }

    [Test]
    public void PrewarmCreatesAllCollisionNodesBeforeMixedAppearanceReuse()
    {
        using var assets = Assets();
        var parent = new Node2D();
        try
        {
            using var pool = new AsteroidPool(parent, assets, 2, 4);
            var root = parent.GetChild<Node2D>(0);
            Assert.That(pool.ShapeCapacity, Is.EqualTo(3));
            Assert.That(pool.ShapeNodeCount, Is.EqualTo(6));
            for (var i = 0; i < root.GetChildCount(); i++)
            {
                Assert.That(root.GetChild(i).GetChildCount(), Is.EqualTo(4));
                for (var shape = 1; shape <= pool.ShapeCapacity; shape++)
                    Assert.That(root.GetChild(i).GetChild<CollisionShape2D>(shape).Disabled, Is.True);
            }
            var record = new AsteroidInstanceRecord(1, 1, 0, Vector2.Zero, 0);
            var body = pool.Activate(record);
            var first = body.GetChild<CollisionShape2D>(1);
            Assert.That(pool.ShapeNodeCount, Is.EqualTo(6));
            Assert.That(body.GetChildCount(), Is.EqualTo(4));
            pool.Release(1);
            Assert.That(first.Disabled, Is.True);

            var complex = record with { InstanceId = 2, AppearanceIndex = 1 };
            Assert.That(pool.Activate(complex), Is.SameAs(body));
            Assert.That(body.GetChild<CollisionShape2D>(1), Is.SameAs(first));
            Assert.That(pool.ShapeNodeCount, Is.EqualTo(6));
            var shapes = new CollisionShape2D[3];
            for (var i = 0; i < shapes.Length; i++)
            {
                shapes[i] = body.GetChild<CollisionShape2D>(i + 1);
                Assert.That(shapes[i].Disabled, Is.False);
                Assert.That(shapes[i].Shape, Is.SameAs(assets.Appearances[1].Shapes[i]));
            }
            pool.Release(2);
            foreach (var shape in shapes) Assert.That(shape.Disabled, Is.True);

            for (var id = 3; id < 15; id++)
            {
                var appearance = id % 2 == 0 ? 1 : 0;
                Assert.That(pool.Activate(record with { InstanceId = id, AppearanceIndex = appearance }), Is.SameAs(body));
                Assert.That(pool.ShapeNodeCount, Is.EqualTo(6));
                Assert.That(body.GetChildCount(), Is.EqualTo(4));
                for (var i = 0; i < shapes.Length; i++)
                {
                    Assert.That(body.GetChild<CollisionShape2D>(i + 1), Is.SameAs(shapes[i]));
                    Assert.That(shapes[i].Disabled, Is.EqualTo(i >= assets.Appearances[appearance].Shapes.Count));
                }
                pool.Release(id);
            }
            pool.EnsureCapacity(4);
            Assert.That(pool.ShapeNodeCount, Is.EqualTo(12), "Capacity preparation must include collision nodes before admission.");
        }
        finally { parent.Free(); }
    }

    [Test]
    public void ExhaustionAndDuplicateActivationLeavePopulationIntact()
    {
        using var assets = Assets();
        var parent = new Node2D();
        try
        {
            var record = new AsteroidInstanceRecord(1, 1, 0, Vector2.Zero, 0);
            using var pool = new AsteroidPool(parent, assets, [record]);
            var body = pool.Activate(record);
            Assert.Throws<InvalidOperationException>(() => pool.Activate(record));
            Assert.Throws<InvalidOperationException>(() => pool.Activate(record with { InstanceId = 2 }));
            Assert.Throws<InvalidOperationException>(() => pool.Activate(record with { InstanceId = 2, AppearanceIndex = 1 }));
            Assert.That(pool.ActiveCount, Is.EqualTo(1));
            Assert.That(body.Visible, Is.True);
            Assert.That(parent.GetChild(0).GetChildCount(), Is.EqualTo(1));
            pool.ReleaseAll();
            Assert.That(pool.ActiveCount, Is.Zero);
            Assert.Throws<InvalidOperationException>(() => pool.Release(1));
            Assert.That(pool.Activate(record with { InstanceId = 100 }), Is.SameAs(body));
        }
        finally { parent.Free(); }
    }
}
