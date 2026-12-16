using Godot;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.SpaceStationSystem;
using sMPGWM.Scripts.VfxSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class SpaceStationPoolTests
{
    [TestCase("trading_station")]
    [TestCase("manufacturing_station")]
    [TestCase("refinery_station")]
    [TestCase("armory_station")]
    public void PackagedTextureProducesCenteredReusableCollisionGeometry(string id)
    {
        var definitions = GameplayDefinitions.Current.SpaceStations;
        var catalogue = SpaceStationPreparation.Current;
        Assert.That(catalogue, Is.Not.Null, "Startup must prepare station assets before placement.");
        Assert.That(catalogue!.Count, Is.EqualTo(definitions.All.Count));
        var index = definitions.GetIndexById(id);
        var definition = definitions.All[index];
        var presentation = definition.Presentation;
        var assets = catalogue.Get(index);
        Assert.That(presentation.Id, Is.EqualTo("standard_station"));
        Assert.That(presentation, Is.SameAs(definitions.All[0].Presentation));
        Assert.That(assets, Is.SameAs(catalogue.Get(0)));
        Assert.That(definition.Icon!.IconTexture.GetSize().X, Is.GreaterThan(0));
        Assert.That(presentation.Explosion, Is.Not.Null);
        Assert.That(VfxAssetProvider.Current.GetExplosion(presentation.Explosion!).Texture.GetWidth(), Is.GreaterThan(0));
        Assert.That(assets.Size, Is.EqualTo(new Vector2(256, 256)));
        Assert.That(assets.Shapes, Is.Not.Empty);
        using var image = assets.Texture.GetImage();
        var generated = SpaceStationColliderBuilder.Build(image, presentation.Id);
        Assert.That(generated, Is.EqualTo(assets.Polygons));
        var covered = 0;
        foreach (var polygon in assets.Polygons)
        {
            Assert.That(polygon.Length, Is.GreaterThanOrEqualTo(3));
            if (Geometry2D.IsPointInPolygon(Vector2.Zero, polygon)) covered++;
        }
        Assert.That(covered, Is.GreaterThan(0), "The opaque central station surface must collide.");
        Assert.That(assets.Radius, Is.GreaterThan(120));
        Assert.That(assets.Radius, Is.LessThan(182));
        Assert.That(SpaceStationPreparation.Checksum, Has.Length.EqualTo(64));
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        Assert.That(SpaceStationPreparation.Current, Is.SameAs(catalogue));
    }

    [Test]
    public void StationsSharingAPresentationUseTheirOwnIcons()
    {
        var definitions = GameplayDefinitions.Current.SpaceStations.All;
        var catalogue = SpaceStationPreparation.Current!;
        var population = new SpaceStationInstance[definitions.Count];
        for (var i = 0; i < population.Length; i++)
            population[i] = new SpaceStationInstance(i + 1, i, 0, new Vector2(400 * i, 0), definitions[i], 0);
        var parent = new Node2D();
        try
        {
            using var pool = new SpaceStationPool(parent, catalogue, population);
            foreach (var station in population)
            {
                var body = pool.Activate(station);
                var assets = catalogue.Get(station.DefinitionIndex);
                Assert.That(body.GetNode<Sprite2D>("StationSprite").Texture, Is.SameAs(assets.Texture));
                Assert.That(body.GetChild<CollisionShape2D>(1).Shape, Is.SameAs(assets.Shapes[0]));
                Assert.That(body.GetNode<Sprite2D>("StationIcon").Texture, Is.SameAs(station.Definition.Icon!.IconTexture));
            }
        }
        finally { parent.Free(); }
    }

    [Test]
    public void PoolReusesStaticBodyAndClearsIdentityShapesAndPresentation()
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var catalogue = SpaceStationPreparation.Current!;
        var assets = catalogue.Get(0);
        var definition = GameplayDefinitions.Current.SpaceStations.All[0];
        var parent = new Node2D();
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(parent);
        try
        {
            var station = new SpaceStationInstance(1, 0, 0, new Vector2(100, 200), definition, 0);
            using var pool = new SpaceStationPool(parent, catalogue, [station]);
            var body = pool.Activate(station);
            Assert.That(body.CollisionLayer, Is.EqualTo(CollisionLayers.Structure));
            Assert.That(body.Position, Is.EqualTo(station.Position));
            Assert.That(body.Rotation, Is.Zero);
            Assert.That(body.StationInstanceId, Is.EqualTo(1));
            var shape = body.GetChild<CollisionShape2D>(1);
            Assert.That(shape.Shape, Is.SameAs(assets.Shapes[0]));
            Assert.That(shape.Disabled, Is.False);
            Assert.That(body.GetNode<Sprite2D>("StationIcon").Position.Y, Is.LessThan(0));
            body.ForceUpdateTransform();
            PhysicsServer2D.BodySetState(body.GetRid(), PhysicsServer2D.BodyState.Transform, body.GlobalTransform);
            var ray = new RayCast2D
            {
                Position = station.Position + Vector2.Up * 200, TargetPosition = Vector2.Down * 400,
                CollisionMask = CollisionLayers.Structure, CollideWithAreas = false
            };
            parent.AddChild(ray);
            ray.ForceRaycastUpdate();
            Assert.That(ray.IsColliding(), Is.True);
            Assert.That(ray.GetCollider(), Is.SameAs(body));
            pool.Suppress(station.Id);
            ray.ForceRaycastUpdate();
            Assert.That(ray.IsColliding(), Is.False);
            ray.Free();
            Assert.That(body.CollisionLayer, Is.Zero);
            Assert.That(body.Visible, Is.False);
            Assert.That(shape.Disabled, Is.False);
            pool.Release(station.Id);
            Assert.That(body.StationInstanceId, Is.Zero);
            Assert.That(body.Transform, Is.EqualTo(Transform2D.Identity));
            Assert.That(shape.Disabled, Is.True);
            Assert.That(PhysicsServer2D.BodyGetSpace(body.GetRid()).IsValid, Is.False);
            var next = new SpaceStationInstance(2, 0, 0, new Vector2(-100, 20), definition, 0);
            Assert.That(pool.Activate(next), Is.SameAs(body));
            Assert.That(body.StationInstanceId, Is.EqualTo(2));
            Assert.That(body.Visible, Is.True);
            Assert.That(shape.Shape, Is.SameAs(assets.Shapes[0]));
            Assert.That(pool.ActiveCount, Is.EqualTo(1));
        }
        finally { parent.Free(); }
    }

    [Test]
    public void DestroyedStationsCannotAcquirePooledBodies()
    {
        SpaceStationPreparation.Prepare(GameplayDefinitions.Current.SpaceStations.All);
        var catalogue = SpaceStationPreparation.Current!;
        var parent = new Node2D();
        try
        {
            var station = new SpaceStationInstance(1, 0, 0, Vector2.Zero, GameplayDefinitions.Current.SpaceStations.All[0], 0);
            using var pool = new SpaceStationPool(parent, catalogue, [station]);
            station.Runtime.Damage(double.MaxValue, 0);
            Assert.Throws<InvalidOperationException>(() => pool.Activate(station));
            Assert.That(pool.ActiveCount, Is.Zero);
        }
        finally { parent.Free(); }
    }
}
