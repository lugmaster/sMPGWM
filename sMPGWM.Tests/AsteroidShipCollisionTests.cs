using Godot;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.AsteroidSystem;
using sMPGWM.Scripts.CollisionSystem;
using sMPGWM.Scripts.GameplayDataSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.ShipSystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests;

[Category("Godot")]
public sealed class AsteroidShipCollisionTests
{
    private const int Steps = 80;

    [TestCase("player")]
    [TestCase("agent")]
    [TestCase("prediction")]
    public void RealShipMovementCollidesWithPreparedAsteroidsWithoutMovingThem(string mode)
    {
        var assets = AsteroidPreparation.Current!;
        var appearance = -1;
        foreach (var definition in assets.Definitions.Appearances)
            if (definition.TypeId == "plain" && definition.FootprintCells.Count == 1)
            { appearance = definition.CatalogueIndex; break; }
        Assert.That(appearance, Is.GreaterThanOrEqualTo(0));
        var centroid = Vector2.Zero;
        var points = assets.Appearances[appearance].Shapes[0].Points;
        foreach (var point in points) centroid += point;
        centroid /= points.Length;
        var obstacle = new AsteroidInstanceRecord(1, 1, appearance, new(10080, 10000), 0);
        var start = new Vector2(10000, obstacle.Position.Y + centroid.Y);
        var clear = Simulate(mode, assets, obstacle, start, false);
        Assert.That(clear[^1].X, Is.GreaterThan(obstacle.Position.X + 30), "The unobstructed control must cross the asteroid.");
        var blocked = Simulate(mode, assets, obstacle, start, true);
        var collisionChangedMotion = false;
        for (var i = 0; i < Steps; i++)
            if (blocked[i].X < clear[i].X - 0.5f) { collisionChangedMotion = true; break; }
        Assert.That(collisionChangedMotion, Is.True, $"{mode} trajectory passed through the asteroid unchanged.");
    }

    private static Vector2[] Simulate(string mode, PreparedAsteroidCatalogue assets,
        AsteroidInstanceRecord obstacle, Vector2 start, bool withObstacle)
    {
        var world = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        using var abilities = new AbilityRuntime(GameplayDefinitions.Current);
        AsteroidPool? pool = null;
        try
        {
            ShipController ship;
            PlayerSession? owner = null;
            if (mode == "agent") ship = world.AgentSpawner.Spawn("alien_fighter", start, 0, 2);
            else
            {
                world.Spawn(new(1, "collision-player", "fighter", start, 0, new Vector2(300, 0)));
                owner = world.Players[1];
                ship = owner.ControlledShip!;
            }
            Assert.That(ship.CollisionMask & CollisionLayers.Asteroid, Is.EqualTo(CollisionLayers.Asteroid));
            ship.InstallMovementConfiguration(ship.MovementConfigurationRevision + 1, new()
            {
                Speed = 300, AfterBurnerSpeed = 300, Acceleration = 1, AfterBurnerAcceleration = 1,
                RotationSpeed = 8, Mass = 0, HasEngine = true, OperatingPermission = true
            });
            ship.Restore(start, 0, new Vector2(300, 0), new(Vector2.Right, 0, true, false, false, false));
            var prediction = new LocalMovementPrediction();
            if (mode == "prediction") prediction.ApplyBaseline(0, ship.CaptureMovementSyncState(1, owner!.ControlGeneration, 0), ship);
            StaticBody2D? body = null;
            if (withObstacle)
            {
                pool = new AsteroidPool(world, assets, [obstacle]);
                body = pool.Activate(obstacle);
                body.ForceUpdateTransform();
                PhysicsServer2D.BodySetState(body.GetRid(), PhysicsServer2D.BodyState.Transform, body.GlobalTransform);
                Assert.That(PhysicsServer2D.BodyGetShapeCount(body.GetRid()), Is.GreaterThan(0), "The asteroid must have registered physics shapes.");
            }
            ship.ForceUpdateTransform();
            PhysicsServer2D.BodySetState(ship.GetRid(), PhysicsServer2D.BodyState.Transform, ship.GlobalTransform);
            Assert.That(PhysicsServer2D.BodyGetState(ship.GetRid(), PhysicsServer2D.BodyState.Transform).AsTransform2D(), Is.EqualTo(ship.GlobalTransform));
            Assert.That(PhysicsServer2D.BodyGetShapeCount(ship.GetRid()), Is.GreaterThan(0), "The authored ship collider must be registered before simulating.");
            var trajectory = new Vector2[Steps];
            for (var tick = 1; tick <= Steps; tick++)
            {
                if (mode == "agent") ship.Agent!.Step(world, abilities, tick);
                if (mode == "prediction") prediction.Step(1, owner!);
                else ship.Simulate(1d / 60);
                trajectory[tick - 1] = ship.GlobalPosition;
                if (body != null)
                    Assert.That(body.Transform, Is.EqualTo(new Transform2D(obstacle.Rotation, obstacle.Position)));
            }
            return trajectory;
        }
        finally { pool?.Dispose(); world.Clear(); world.Free(); }
    }
}
