using Godot;
using sMPGWM.Scripts.MovementSystem;
using sMPGWM.Scripts.AbilitySystem;
using sMPGWM.Scripts.GameConfigSystem;
using sMPGWM.Scripts.GamePlaySystem;
using sMPGWM.Scripts.WorldSystem;

namespace sMPGWM.Tests.MovementSystem;

public sealed class ShipLocalAvoidanceTests
{
    [Test, Category("Godot")]
    public void WarmedNeighbourIndexAndSteeringDoNotAllocate()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            var observer = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            for (var i = 1; i <= 24; i++)
                world.AgentSpawner.Spawn("alien_fighter", new(i * 300, i % 3 * 400), 0, 2);
            var result = Vector2.Zero;
            for (var i = 0; i < 64; i++)
            {
                world.ShipNeighbours.Rebuild(world);
                result += ShipLocalAvoidance.Steer(world, observer, Vector2.Right);
            }
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 128; i++)
            {
                world.ShipNeighbours.Rebuild(world);
                result += ShipLocalAvoidance.Steer(world, observer, Vector2.Right);
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(result.X, Is.GreaterThan(0));
            Assert.That(allocated, Is.Zero);
        }
        finally { world.Free(); }
    }

    [Test, Category("Godot")]
    public void BroadphasePreservesFastApproachingNeighboursAndExcludesDistantRows()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        try
        {
            var observer = world.AgentSpawner.Spawn("alien_fighter", Vector2.Zero, 0, 2);
            var approaching = world.AgentSpawner.Spawn("alien_fighter", new(350, 0), 0, 2);
            approaching.Velocity = new(-1000, 0);
            for (var i = 1; i <= 12; i++)
                world.AgentSpawner.Spawn("alien_fighter", new(0, i * 2000), 0, 2);
            world.ShipNeighbours.Rebuild(world);
            var expected = ShipLocalAvoidance.Repulsion(approaching.GlobalPosition, approaching.Velocity,
                string.CompareOrdinal(observer.EntityId, approaching.EntityId) < 0).LimitLength() * 2;
            Assert.That(ShipLocalAvoidance.Steer(world, observer, Vector2.Zero), Is.EqualTo(expected.LimitLength()));
            Assert.That(world.ShipNeighbours.Query(Vector2.Zero, 446).Length, Is.EqualTo(2));

            world.DestroyEntity(approaching.EntityId);
            world.ShipNeighbours.Rebuild(world);
            Assert.That(ShipLocalAvoidance.Steer(world, observer, Vector2.Zero), Is.EqualTo(Vector2.Zero));
            world.ShipNeighbours.Clear();
            Assert.That(world.ShipNeighbours.Query(Vector2.Zero, 100000).Length, Is.Zero);
        }
        finally { world.Free(); }
    }

    [Test, Category("Godot")]
    public void CrowdedAgentsSeparateWhileKeepingCombatAim()
    {
        var world = new GameWorld { AuthoritativeItems = true };
        ((SceneTree)Engine.GetMainLoop()).Root.GetNode("Tests").AddChild(world);
        using var abilities = new AbilityRuntime(GameplayTestData.Load());
        try
        {
            world.ApproveSpawn(1, new("fighter"));
            world.Players[1].ControlledShip!.GlobalPosition = new(200, 0);
            var first = world.AgentSpawner.Spawn("alien_fighter", new(0, -20), 0, 2);
            var second = world.AgentSpawner.Spawn("alien_fighter", new(0, 20), 0, 2);
            world.ShipNeighbours.Rebuild(world);
            first.Agent!.Step(world, abilities, 1);
            second.Agent!.Step(world, abilities, 1);
            first.Agent.Step(world, abilities, 1 + GameConfig.EnemyReactionTicks);
            second.Agent.Step(world, abilities, 1 + GameConfig.EnemyReactionTicks);
            Assert.That(first.ShipInputState.Direction.Y, Is.LessThan(0));
            Assert.That(second.ShipInputState.Direction.Y, Is.GreaterThan(0));
            Assert.That(first.ShipInputState.Brake, Is.False);
            Assert.That(second.ShipInputState.Brake, Is.False);
            Assert.That(first.ShipInputState.AimAngle, Is.EqualTo(new Vector2(200, 20).Angle()));
            Assert.That(second.ShipInputState.AimAngle, Is.EqualTo(new Vector2(200, -20).Angle()));
            Assert.That(first.ShipInputState.Direction.Length(), Is.LessThanOrEqualTo(1));
        }
        finally { world.Free(); }
    }

    [Test]
    public void DistantAndDivergingShipsNeedNoSteering()
    {
        Assert.That(ShipLocalAvoidance.Repulsion(new(150, 0), Vector2.Zero, true), Is.EqualTo(Vector2.Zero));
        Assert.That(ShipLocalAvoidance.Repulsion(new(150, 0), new(500, 0), true), Is.EqualTo(Vector2.Zero));
    }

    [Test]
    public void NeighboursSeparateWithEqualAndOppositeSteering()
    {
        var left = ShipLocalAvoidance.Repulsion(new(40, 0), Vector2.Zero, true);
        var right = ShipLocalAvoidance.Repulsion(new(-40, 0), Vector2.Zero, false);
        Assert.That(left.X, Is.LessThan(0));
        Assert.That(right, Is.EqualTo(-left));
        Assert.That(left.Length(), Is.LessThanOrEqualTo(1));
    }

    [Test]
    public void HeadOnApproachSteersBeforeShipsTouch()
    {
        var left = ShipLocalAvoidance.Repulsion(new(120, 0), new(-400, 0), true);
        var right = ShipLocalAvoidance.Repulsion(new(-120, 0), new(400, 0), false);
        Assert.That(left.Y, Is.Not.Zero);
        Assert.That(right, Is.EqualTo(-left));
    }

    [Test]
    public void CoincidentShipsUseStableOppositeDirections()
    {
        var first = ShipLocalAvoidance.Repulsion(Vector2.Zero, Vector2.Zero, true);
        var second = ShipLocalAvoidance.Repulsion(Vector2.Zero, Vector2.Zero, false);
        Assert.That(first.IsFinite(), Is.True);
        Assert.That(first.Length(), Is.EqualTo(1));
        Assert.That(second, Is.EqualTo(-first));
    }
}
